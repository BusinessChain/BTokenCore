import BTokenModel.Parser
import BTokenModel.ForkChoice

namespace BTokenModel

@[extern "btoken_sha256"]
opaque sha256Native : @& ByteArray → ByteArray

@[extern "btoken_hash160"]
opaque hash160Native : @& ByteArray → ByteArray

@[extern "btoken_verify_signature"]
opaque verifySignatureNative : @& ByteArray → @& ByteArray → @& ByteArray → Bool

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

def parseEvents : Nat → List UInt8 → Option (List (EventForkChoice ByteArray))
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
        let (bytesBlock, rest) ← readSized bytes
        if bytesBlock.size < COUNT_HEADER_BYTES then
          none
        let hash := cryptoNative.computeHash256 (bytesBlock.extract 0 COUNT_HEADER_BYTES)
        pure (EventForkChoice.blockBToken hash bytesBlock, rest)
      | _ => none
    let events ← parseEvents count rest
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

def callForkChoice (request : List UInt8) : Except String ByteArray := do
  let (hashRoot, rest) ← require "Request lacks the root hash." (readBytes LENGTH_HASH256 request)
  let (iDToken, rest) ← require "Request lacks the IDToken." (readBytes LENGTH_ID_TOKEN rest)
  let (countEvents, rest) ← require "Request lacks the count of events." (VarInt.getInt rest)
  let events ← require "Request holds an invalid event." (parseEvents countEvents rest)
  let headerRoot : HeaderAnchored :=
    { hash := hashRoot
      hashPrevious := none
      height := 0
      hashBlockBitcoin := ByteArray.empty }
  let accept := fun (accounts : List Account) (header : HeaderAnchored) (bytesBlock : ByteArray) =>
    insertBlockSerialized iDToken accounts bytesBlock.data.toList header.height
  let node := events.foldl
    (fun (node : NodeForkChoice ByteArray (List Account)) (event : EventForkChoice ByteArray) =>
      node.handle cryptoNative.sha256 iDToken accept (fun _ => []) event)
    (NodeForkChoice.create headerRoot [])
  pure (node.tip.hash ++ bytesLE 4 node.tip.height ++ serializeAccounts (node.computeStateTip accept))

@[export btoken_lean_call]
def callNative (function : UInt32) (request : ByteArray) : ByteArray :=
  let bytes := request.data.toList
  let result :=
    match function with
    | 1 => callVerifyBlock bytes
    | 2 => callInsertBlock bytes
    | 3 => callInstall bytes
    | 4 => callForkChoice bytes
    | _ => throw s!"Unknown function {function}."
  match result with
  | .ok payload => ByteArray.mk #[0] ++ payload
  | .error message => ByteArray.mk #[1] ++ message.toUTF8

end BTokenModel
