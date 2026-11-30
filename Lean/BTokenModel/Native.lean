import BTokenModel.Parser
import BTokenModel.ForkChoice

namespace BTokenModel

@[extern "btoken_sha256"]
opaque sha256Native : @& ByteArray → ByteArray

@[extern "btoken_hash160"]
opaque hash160Native : @& ByteArray → ByteArray

@[extern "btoken_verify_signature"]
opaque verifySignatureNative : @& ByteArray → @& ByteArray → @& ByteArray → Bool

@[extern "btoken_accept"]
opaque acceptNative : UInt32 → @& ByteArray → @& ByteArray → UInt32 → ByteArray

@[extern "btoken_install_at"]
opaque installAtNative : UInt32 → @& ByteArray → UInt32 → ByteArray

def cryptoNative : Crypto :=
  { sha256 := fun (data : ByteArray) => sha256Native data
    hash160 := fun (data : ByteArray) => hash160Native data
    verifySignature := fun (message key signature : ByteArray) => verifySignatureNative message key signature }

def ID_TOKEN_TESTBENCH : ByteArray := ByteArray.mk #[0x42, 0x54, 0x4B, 0x00]
def COUNT_HEADER_BYTES : Nat := 136

def require {α : Type} (error : String) : Option α → Except String α
  | some value => pure value
  | none => throw error

def insertBlockSerialized (iDToken : ByteArray) (accounts : List Account) (bytes : List UInt8) (height : Nat) :
    Except String (List Account) := do
  let block ← require "Block cannot be parsed." (parseBlock bytes height)
  verifyBlock cryptoNative iDToken block
  insertBlock cryptoNative accounts block

def callVerifyBlock (request : List UInt8) : Except String ByteArray := do
  let (height, rest) ← require "Request lacks the height." (readLE 4 request)
  let block ← require "Block cannot be parsed." (parseBlock rest height)
  verifyBlock cryptoNative ID_TOKEN_TESTBENCH block
  pure ByteArray.empty

def callInsertBlock (request : List UInt8) : Except String ByteArray := do
  let (accounts, rest) ← require "Request lacks the account database." (parseAccounts request)
  let (height, rest) ← require "Request lacks the height." (readLE 4 rest)
  let accounts ← insertBlockSerialized ID_TOKEN_TESTBENCH accounts rest height
  pure (serializeAccounts accounts)

def callSerializeSegment (request : List UInt8) : Except String ByteArray := do
  let (indexSegment, rest) ← require "Request lacks the segment index." (readLE 4 request)
  let (accounts, _) ← require "Request lacks the accounts." (parseAccounts rest)
  serializeSegment accounts indexSegment

def callIsSegmentValid (request : List UInt8) : Except String ByteArray := do
  let (indexSegment, segment) ← require "Request lacks the segment index." (readLE 4 request)
  pure (ByteArray.mk #[if (parseSegment segment.toByteArray indexSegment).isSome then 1 else 0])

def readSized (bytes : List UInt8) : Option (ByteArray × List UInt8) := do
  let (length, rest) ← VarInt.getInt bytes
  readBytes length rest

def callInstall (request : List UInt8) : Except String ByteArray := do
  let (countSweeps, rest) ← require "Request lacks the count of sweeps." (VarInt.getInt request)
  let sweeps ← parseSweeps countSweeps rest
  let accounts ← install cryptoNative sweeps
  pure (serializeAccounts accounts)
where
  parseSweeps : Nat → List UInt8 → Except String (List (ByteArray × Block))
    | 0, _ => pure []
    | count + 1, bytes => do
      let (segment, rest) ← require "Request lacks a segment." (readSized bytes)
      let (height, rest) ← require "Request lacks the height of a sweep." (readLE 4 rest)
      let (bytesBlock, rest) ← require "Request lacks the block of a sweep." (readSized rest)
      let block ← require "Block of a sweep cannot be parsed." (parseBlock bytesBlock.data.toList height)
      let sweeps ← parseSweeps count rest
      pure ((segment, block) :: sweeps)

def parseEvents {β : Type} (parseBlockBToken : List UInt8 → Option (ByteArray × β × List UInt8)) :
    Nat → List UInt8 → Option (List (EventForkChoice β))
  | 0, _ => some []
  | count + 1, typeEvent :: bytes => do
    let (event, rest) ←
      match typeEvent with
      | 1 => do
        let (hash, rest) ← readBytes LENGTH_HASH256 bytes
        let (countAnchors, rest) ← VarInt.getInt rest
        let (anchors, rest) ← parseAnchors countAnchors rest
        pure (EventForkChoice.blockBitcoin hash anchors, rest)
      | 2 => do
        let (hash, rest) ← readBytes LENGTH_HASH256 bytes
        pure (EventForkChoice.rollBackBlockBitcoin hash, rest)
      | 3 => do
        let (hash, block, rest) ← parseBlockBToken bytes
        pure (EventForkChoice.blockBToken hash block, rest)
      | 4 => do
        let (hash, rest) ← readBytes LENGTH_HASH256 bytes
        pure (EventForkChoice.blockBTokenRejected hash, rest)
      | _ => none
    let events ← parseEvents parseBlockBToken count rest
    pure (event :: events)
  | _ + 1, [] => none
where
  parseAnchors : Nat → List UInt8 → Option (List TXOutputTokenAnchor × List UInt8)
    | 0, bytes => some ([], bytes)
    | count + 1, bytes => do
      let (iDToken, rest) ← readBytes LENGTH_ID_TOKEN bytes
      let (hashBlockReferenced, rest) ← readBytes LENGTH_HASH256 rest
      let (hashBlockPreviousReferenced, rest) ← readBytes LENGTH_HASH256 rest
      let (anchors, rest) ← parseAnchors count rest
      pure ({ iDToken, hashBlockReferenced, hashBlockPreviousReferenced } :: anchors, rest)

def parseRoot (request : List UInt8) : Except String (HeaderAnchored × ByteArray × List UInt8) := do
  let (hashRoot, rest) ← require "Request lacks the root hash." (readBytes LENGTH_HASH256 request)
  let (iDToken, rest) ← require "Request lacks the IDToken." (readBytes LENGTH_ID_TOKEN rest)
  let headerRoot : HeaderAnchored :=
    { hash := hashRoot
      hashPrevious := none
      height := 0
      hashBlockBitcoin := ByteArray.empty }
  pure (headerRoot, iDToken, rest)

def handleEvents {β σ : Type} (node : NodeForkChoice β σ) (iDToken : ByteArray)
    (accept : σ → HeaderAnchored → β → Except String σ) (installAt : HeaderAnchored → σ)
    (events : List (EventForkChoice β)) : NodeForkChoice β σ :=
  events.foldl
    (fun (node : NodeForkChoice β σ) (event : EventForkChoice β) => node.handle cryptoNative.sha256 iDToken accept installAt event)
    node

def callForkChoice (request : List UInt8) : Except String ByteArray := do
  let (headerRoot, iDToken, rest) ← parseRoot request
  let (countEvents, rest) ← require "Request lacks the count of events." (VarInt.getInt rest)
  let parseBlockBToken := fun (bytes : List UInt8) => do
    let (bytesBlock, rest) ← readSized bytes
    if bytesBlock.size < COUNT_HEADER_BYTES then
      none
    pure (cryptoNative.computeHash256 (bytesBlock.extract 0 COUNT_HEADER_BYTES), bytesBlock, rest)
  let events ← require "Request holds an invalid event." (parseEvents parseBlockBToken countEvents rest)
  let accept := fun (accounts : List Account) (header : HeaderAnchored) (bytesBlock : ByteArray) =>
    insertBlockSerialized iDToken accounts bytesBlock.data.toList header.height
  let node := handleEvents (NodeForkChoice.create headerRoot []) iDToken accept (fun _ => []) events
  pure (node.tip.hash ++ bytesLE 4 node.tip.height ++ serializeAccounts (node.computeStateTip accept))

initialize nodesNative : IO.Ref (Array (IO.Ref (ByteArray × NodeForkChoice Unit ByteArray))) ← IO.mkRef #[]

def callCreateNode (request : List UInt8) : ExceptT String IO ByteArray := do
  let (headerRoot, iDToken, _) ← parseRoot request
  let node ← IO.mkRef (iDToken, NodeForkChoice.create headerRoot headerRoot.hash)
  let nodes ← nodesNative.get
  nodesNative.set (nodes.push node)
  pure (bytesLE 4 nodes.size)

def callHandleEvent (request : List UInt8) : ExceptT String IO ByteArray := do
  let (numberNode, rest) ← require "Request lacks the node number." (readLE 4 request)
  let some refNode := (← nodesNative.get)[numberNode]? | throw "Node is not created."
  let (iDToken, node) ← refNode.get
  let parseBlockBToken := fun (bytes : List UInt8) => do
    let (hash, rest) ← readBytes LENGTH_HASH256 bytes
    pure (hash, (), rest)
  let events ← require "Request holds an invalid event." (parseEvents parseBlockBToken 1 rest)
  let accept := fun (state : ByteArray) (header : HeaderAnchored) (_ : Unit) =>
    let stateNext := acceptNative numberNode.toUInt32 state header.hash header.height.toUInt32
    if stateNext.size == 0 then throw "Block rejected." else pure stateNext
  let installAt := fun (header : HeaderAnchored) => installAtNative numberNode.toUInt32 header.hash header.height.toUInt32
  let node := handleEvents node iDToken accept installAt events
  refNode.set (iDToken, node)
  pure (node.tip.hash ++ bytesLE 4 node.tip.height)

@[export btoken_lean_call]
def callNative (function : UInt32) (request : ByteArray) : IO ByteArray := do
  let bytes := request.data.toList
  let result : ExceptT String IO ByteArray :=
    match function with
    | 1 => callVerifyBlock bytes
    | 2 => callInsertBlock bytes
    | 3 => callInstall bytes
    | 4 => callForkChoice bytes
    | 5 => callCreateNode bytes
    | 6 => callHandleEvent bytes
    | 7 => pure request
    | 8 => pure (sha256Native request)
    | 9 => callSerializeSegment bytes
    | 10 => callIsSegmentValid bytes
    | _ => throw s!"Unknown function {function}."
  match ← result.run with
  | .ok payload => pure (ByteArray.mk #[0] ++ payload)
  | .error message => pure (ByteArray.mk #[1] ++ message.toUTF8)

end BTokenModel
