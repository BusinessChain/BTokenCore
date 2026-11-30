import BTokenModel.TX

namespace BTokenModel

def COUNT_MAX_BLOCKS_STORED : Nat := 2054
def BITCOIN_REORG_MARGIN : Nat := 6

def drawAnchorsWinner (sha256 : ByteArray → ByteArray) (hashBlockBitcoin : ByteArray)
    (anchors : List TXOutputTokenAnchor) : List TXOutputTokenAnchor :=
  (anchors.foldl
    (fun (winners : List (ByteArray × TXOutputTokenAnchor)) (anchor : TXOutputTokenAnchor) =>
      let score := sha256 (hashBlockBitcoin ++ anchor.hashBlockReferenced ++ anchor.hashBlockPreviousReferenced)
      let isSameToken := fun (winner : ByteArray × TXOutputTokenAnchor) => bytesEqual winner.2.iDToken anchor.iDToken
      match winners.find? isSameToken with
      | none => winners ++ [(score, anchor)]
      | some (scoreWinner, _) =>
        if isLessThan score scoreWinner then
          winners.map fun (winner : ByteArray × TXOutputTokenAnchor) => if isSameToken winner then (score, anchor) else winner
        else
          winners)
    []).map Prod.snd

structure HeaderAnchored where
  hash : ByteArray
  hashPrevious : Option ByteArray
  height : Nat
  hashBlockBitcoin : ByteArray

structure NodeForkChoice (β σ : Type) where
  headers : List HeaderAnchored
  blocks : List (ByteArray × β)
  base : HeaderAnchored
  stateBase : σ
  tip : HeaderAnchored
  hashesRejected : List ByteArray

inductive EventForkChoice (β : Type) where
  | blockBitcoin (hash : ByteArray) (anchors : List TXOutputTokenAnchor)
  | rollBackBlockBitcoin (hash : ByteArray)
  | blockBToken (hash : ByteArray) (block : β)
  | blockBTokenRejected (hash : ByteArray)

namespace NodeForkChoice

variable {β σ : Type}

def create (headerRoot : HeaderAnchored) (stateRoot : σ) : NodeForkChoice β σ :=
  { headers := [headerRoot], blocks := [], base := headerRoot, stateBase := stateRoot, tip := headerRoot, hashesRejected := [] }

def findHeader (node : NodeForkChoice β σ) (hash : ByteArray) : Option HeaderAnchored :=
  node.headers.find? fun (header : HeaderAnchored) => bytesEqual header.hash hash

def findBlock (node : NodeForkChoice β σ) (header : HeaderAnchored) : Option β :=
  (node.blocks.find? fun (entry : ByteArray × β) => bytesEqual entry.1 header.hash).map Prod.snd

def findPrevious (node : NodeForkChoice β σ) (header : HeaderAnchored) : Option HeaderAnchored :=
  header.hashPrevious.bind node.findHeader

def getAncestors (node : NodeForkChoice β σ) (header : HeaderAnchored) : List HeaderAnchored :=
  walk (node.headers.length + 1) header []
where
  walk : Nat → HeaderAnchored → List HeaderAnchored → List HeaderAnchored
    | 0, _, ancestors => ancestors
    | fuel + 1, current, ancestors =>
      match node.findPrevious current with
      | some previous => walk fuel previous (current :: ancestors)
      | none => current :: ancestors

def getPathFromBase (node : NodeForkChoice β σ) (header : HeaderAnchored) : Option (List HeaderAnchored) :=
  match (node.getAncestors header).dropWhile fun (ancestor : HeaderAnchored) => !bytesEqual ancestor.hash node.base.hash with
  | _ :: path => some path
  | [] => none

def isAncestorOfTip (node : NodeForkChoice β σ) (header : HeaderAnchored) : Bool :=
  (node.getAncestors node.tip).any fun (ancestor : HeaderAnchored) => bytesEqual ancestor.hash header.hash

def getHeightBlockStoredOldest (node : NodeForkChoice β σ) : Nat :=
  node.tip.height + 1 - COUNT_MAX_BLOCKS_STORED

def getPathFromFork (node : NodeForkChoice β σ) (header : HeaderAnchored) : List HeaderAnchored :=
  (node.getAncestors header).dropWhile node.isAncestorOfTip

def reinstallWhenForkBelowBase (node : NodeForkChoice β σ) (installAt : HeaderAnchored → σ) (header : HeaderAnchored) :
    NodeForkChoice β σ :=
  match node.getPathFromBase header with
  | some _ => node
  | none =>
    match (node.getAncestors header).find? fun (ancestor : HeaderAnchored) => ancestor.height == header.height - BITCOIN_REORG_MARGIN with
    | some baseNew => { node with base := baseNew, stateBase := installAt baseNew, tip := baseNew }
    | none => node

def cutOff (node : NodeForkChoice β σ) (header : HeaderAnchored) : NodeForkChoice β σ :=
  let headers := collect node.headers.length [header.hash] node.headers
  { node with
    headers := headers
    blocks := node.blocks.filter fun (entry : ByteArray × β) =>
      headers.any fun (remaining : HeaderAnchored) => bytesEqual remaining.hash entry.1 }
where
  collect : Nat → List ByteArray → List HeaderAnchored → List HeaderAnchored
    | 0, _, headers => headers
    | fuel + 1, hashesRemoved, headers =>
      let isRemoved := fun (candidate : HeaderAnchored) =>
        hashesRemoved.any fun (hash : ByteArray) => bytesEqual hash candidate.hash || candidate.hashPrevious.any (bytesEqual hash)
      if headers.any isRemoved then
        collect fuel (hashesRemoved ++ (headers.filter isRemoved).map HeaderAnchored.hash) (headers.filter fun (candidate : HeaderAnchored) => !isRemoved candidate)
      else
        headers

def validatePath (node : NodeForkChoice β σ) (accept : σ → HeaderAnchored → β → Except String σ)
    (path : List HeaderAnchored) : HeaderAnchored × σ × Option HeaderAnchored :=
  walk node.base node.stateBase path
where
  walk : HeaderAnchored → σ → List HeaderAnchored → HeaderAnchored × σ × Option HeaderAnchored
    | reached, state, [] => (reached, state, none)
    | reached, state, header :: rest =>
      match node.findBlock header with
      | none => (reached, state, none)
      | some block =>
        match accept state header block with
        | .ok stateNext => walk header stateNext rest
        | .error _ => (reached, state, some header)

def computeStateTip (node : NodeForkChoice β σ) (accept : σ → HeaderAnchored → β → Except String σ) : σ :=
  match node.getPathFromBase node.tip with
  | some path => (node.validatePath accept path).2.1
  | none => node.stateBase

def findTallest (headers : List HeaderAnchored) (isPreferred : HeaderAnchored → Bool) : Option HeaderAnchored :=
  headers.foldl
    (fun (tallest : Option HeaderAnchored) (header : HeaderAnchored) =>
      match tallest with
      | none => some header
      | some current =>
        if header.height > current.height || header.height == current.height && isPreferred header && !isPreferred current then
          some header
        else
          tallest)
    none

def dropForksDeep (node : NodeForkChoice β σ) : NodeForkChoice β σ :=
  let heightOldest := node.getHeightBlockStoredOldest
  let rootsForkDeep := node.headers.filter fun (header : HeaderAnchored) =>
    !node.isAncestorOfTip header &&
      match node.findPrevious header with
      | some previous => node.isAncestorOfTip previous && previous.height < heightOldest
      | none => false
  rootsForkDeep.foldl cutOff node

def advanceBase (node : NodeForkChoice β σ) (accept : σ → HeaderAnchored → β → Except String σ) : NodeForkChoice β σ :=
  if node.base.height + COUNT_MAX_BLOCKS_STORED < node.tip.height then
    match (node.getAncestors node.tip).find? fun (ancestor : HeaderAnchored) => ancestor.height == node.tip.height - COUNT_MAX_BLOCKS_STORED with
    | some baseNew =>
      match node.getPathFromBase baseNew with
      | some path => { node with base := baseNew, stateBase := (node.validatePath accept path).2.1 }
      | none => node
    | none => node
  else
    node

def updateTip (node : NodeForkChoice β σ) (accept : σ → HeaderAnchored → β → Except String σ)
    (installAt : HeaderAnchored → σ) : NodeForkChoice β σ :=
  (loop ((node.headers.length + 1) * (node.headers.length + 1)) node).advanceBase accept
where
  loop : Nat → NodeForkChoice β σ → NodeForkChoice β σ
    | 0, current => current.dropForksDeep
    | fuel + 1, current =>
      let candidates := current.headers.filterMap fun (header : HeaderAnchored) =>
        if header.height > current.tip.height then
          if (current.getPathFromFork header).all fun (step : HeaderAnchored) => (current.findBlock step).isSome then
            match (current.reinstallWhenForkBelowBase installAt header).getPathFromBase header with
            | some path =>
              if path.all fun (step : HeaderAnchored) => (current.findBlock step).isSome then some (header, path) else none
            | none => none
          else
            none
        else
          none
      match findTallest (candidates.map Prod.fst) (fun _ => false) with
      | none => current.dropForksDeep
      | some tallest =>
        match candidates.find? fun (candidate : HeaderAnchored × List HeaderAnchored) => bytesEqual candidate.1.hash tallest.hash with
        | none => current.dropForksDeep
        | some (_, path) =>
          let reinstalled := current.reinstallWhenForkBelowBase installAt tallest
          let (reached, _, rejected) := reinstalled.validatePath accept path
          let switched := { reinstalled with tip := reached }
          loop fuel (match rejected with
            | some header => switched.cutOff header
            | none => switched)

def insertHeaderPlaceholder (node : NodeForkChoice β σ) (hashBlockBitcoin : ByteArray)
    (anchor : TXOutputTokenAnchor) : NodeForkChoice β σ :=
  if node.hashesRejected.any (bytesEqual anchor.hashBlockReferenced) then
    node
  else
  match node.findHeader anchor.hashBlockReferenced, node.findHeader anchor.hashBlockPreviousReferenced with
  | none, some previous =>
    if previous.height ≥ node.getHeightBlockStoredOldest then
      { node with
        headers := node.headers ++ [{
          hash := anchor.hashBlockReferenced
          hashPrevious := some anchor.hashBlockPreviousReferenced
          height := previous.height + 1
          hashBlockBitcoin := hashBlockBitcoin }] }
    else
      node
  | _, _ => node

def resyncWhenBehindWindowStored (node : NodeForkChoice β σ) (installAt : HeaderAnchored → σ) : NodeForkChoice β σ :=
  match findTallest node.headers fun (header : HeaderAnchored) => node.isAncestorOfTip header || (node.getAncestors header).any fun (ancestor : HeaderAnchored) => bytesEqual ancestor.hash node.tip.hash with
  | some tallest =>
    if node.tip.height + COUNT_MAX_BLOCKS_STORED < tallest.height then
      match (node.getAncestors tallest).find? fun (ancestor : HeaderAnchored) => ancestor.height == tallest.height - COUNT_MAX_BLOCKS_STORED with
      | some baseNew => { node with blocks := [], base := baseNew, stateBase := installAt baseNew, tip := baseNew }
      | none => node
    else
      node
  | none => node

def backOffRejected (node : NodeForkChoice β σ) (installAt : HeaderAnchored → σ) (hash : ByteArray) : NodeForkChoice β σ :=
  let noted : NodeForkChoice β σ := { node with hashesRejected := node.hashesRejected ++ [hash] }
  match node.findHeader hash with
  | some header =>
    match node.findPrevious header with
    | some previous =>
      let backedOff : NodeForkChoice β σ :=
        if node.isAncestorOfTip header then
          match node.getPathFromBase header with
          | some (_ :: _) => { noted with tip := previous }
          | _ => { noted with base := previous, stateBase := installAt previous, tip := previous }
        else
          noted
      backedOff.cutOff header
    | none => noted
  | none => noted

def handle (node : NodeForkChoice β σ) (sha256 : ByteArray → ByteArray) (iDToken : ByteArray)
    (accept : σ → HeaderAnchored → β → Except String σ) (installAt : HeaderAnchored → σ) :
    EventForkChoice β → NodeForkChoice β σ
  | .blockBitcoin hash anchors =>
    let winners := (drawAnchorsWinner sha256 hash anchors).filter fun (anchor : TXOutputTokenAnchor) => bytesEqual anchor.iDToken iDToken
    let inserted := winners.foldl (fun (current : NodeForkChoice β σ) (anchor : TXOutputTokenAnchor) => current.insertHeaderPlaceholder hash anchor) node
    (inserted.resyncWhenBehindWindowStored installAt).updateTip accept installAt
  | .rollBackBlockBitcoin hash =>
    let anchored := node.headers.filter fun (header : HeaderAnchored) => bytesEqual header.hashBlockBitcoin hash
    let rolledBack := anchored.foldl
      (fun (current : NodeForkChoice β σ) (header : HeaderAnchored) =>
        let current :=
          if current.isAncestorOfTip header then
            match current.findPrevious header with
            | some previous => { current with tip := previous }
            | none => current
          else
            current
        current.cutOff header)
      node
    rolledBack.updateTip accept installAt
  | .blockBToken hash block =>
    match node.findHeader hash, node.blocks.any fun (entry : ByteArray × β) => bytesEqual entry.1 hash with
    | some _, false => ({ node with blocks := node.blocks ++ [(hash, block)] } : NodeForkChoice β σ).updateTip accept installAt
    | _, _ => node
  | .blockBTokenRejected hash => (node.backOffRejected installAt hash).updateTip accept installAt

end NodeForkChoice

end BTokenModel
