import BTokenModel.Bytes
import BTokenModel.Crypto

namespace BTokenModel

def BLOCK_REWARD_INITIAL : Int := 20000000000
def PERIOD_HALVENING_BLOCK_REWARD : Nat := 52500
def SUPPLY_MAX : Int := 2 * BLOCK_REWARD_INITIAL * PERIOD_HALVENING_BLOCK_REWARD

def LENGTH_HASH256 : Nat := 32
def LENGTH_ID_TOKEN : Nat := 4
def LENGTH_SCRIPT_ANCHOR_TOKEN : Nat := 5 + LENGTH_ID_TOKEN + 2 * LENGTH_HASH256

def PREFIX_P2PKH : ByteArray := ByteArray.mk #[0x76, 0xA9, 0x14]
def POSTFIX_P2PKH : ByteArray := ByteArray.mk #[0x88, 0xAC]
def PREFIX_ANCHOR_TOKEN : ByteArray :=
  ByteArray.mk #[0x6A, (LENGTH_SCRIPT_ANCHOR_TOKEN - 2).toUInt8, 0x42, 0x54, 0x4B]

structure TXOutputTokenAnchor where
  iDToken : ByteArray
  hashBlockReferenced : ByteArray
  hashBlockPreviousReferenced : ByteArray

def TXOutputTokenAnchor.serializeData (anchor : TXOutputTokenAnchor) : ByteArray :=
  anchor.iDToken ++ anchor.hashBlockReferenced ++ anchor.hashBlockPreviousReferenced

inductive TXOutput where
  | p2pkh (value : Int) (iDAccount : ByteArray)
  | tokenAnchor (value : Int) (anchor : TXOutputTokenAnchor)
  | other (value : Int) (script : ByteArray)

def TXOutput.getValue : TXOutput → Int
  | .p2pkh value _ => value
  | .tokenAnchor value _ => value
  | .other value _ => value

def TXOutput.getScript : TXOutput → ByteArray
  | .p2pkh _ iDAccount => PREFIX_P2PKH ++ iDAccount ++ POSTFIX_P2PKH
  | .tokenAnchor _ anchor => PREFIX_ANCHOR_TOKEN ++ anchor.serializeData
  | .other _ script => script

def serializeTXOutputs (tXOutputs : List TXOutput) : ByteArray :=
  tXOutputs.foldl
    (fun (bytes : ByteArray) (tXOutput : TXOutput) =>
      bytes ++ bytesLE 8 tXOutput.getValue ++ VarInt.getBytes tXOutput.getScript.size ++ tXOutput.getScript)
    (VarInt.getBytes tXOutputs.length)

structure TXBToken where
  keyPublic : ByteArray
  heightAccountCreated : Nat
  nonce : Nat
  fee : Int
  tXOutputs : List TXOutput
  lockTime : Nat
  signature : ByteArray

def TXBToken.serializeUnsigned (tX : TXBToken) : ByteArray :=
  tX.keyPublic ++ bytesLE 4 tX.heightAccountCreated ++ bytesLE 4 tX.nonce ++ bytesLE 8 tX.fee ++
    serializeTXOutputs tX.tXOutputs ++ bytesLE 4 tX.lockTime

def TXBToken.computeHash (tX : TXBToken) (crypto : Crypto) : ByteArray :=
  crypto.computeHash256 tX.serializeUnsigned

def TXBToken.getValueOutputs (tX : TXBToken) : Int :=
  tX.tXOutputs.foldl
    (fun (value : Int) (tXOutput : TXOutput) =>
      match tXOutput with
      | .p2pkh valueOutput _ => value + valueOutput
      | _ => value)
    0

def TXBToken.getTokenAnchors (tX : TXBToken) : List TXOutputTokenAnchor :=
  tX.tXOutputs.filterMap fun (tXOutput : TXOutput) =>
    match tXOutput with
    | .tokenAnchor _ anchor => some anchor
    | _ => none

def TXBToken.isLockTimeValid (tX : TXBToken) (heightBlock : Nat) : Bool :=
  tX.getTokenAnchors.isEmpty || tX.lockTime + 1 == heightBlock

def verifyTX (crypto : Crypto) (iDToken : ByteArray) (isCoinbase : Bool) (tX : TXBToken) :
    Except String Unit := do
  if tX.fee < 0 ∨ tX.fee > SUPPLY_MAX then
    throw s!"Fee {tX.fee} of TX out of range."
  let _ ← tX.tXOutputs.foldlM
    (fun (valueTX : Int) (tXOutput : TXOutput) =>
      match tXOutput with
      | .p2pkh value _ =>
        if value < 0 ∨ value > SUPPLY_MAX - valueTX then
          throw s!"Value {value} of TX output out of range."
        else
          pure (valueTX + value)
      | .tokenAnchor value _ =>
        if value ≠ 0 then
          throw "Value of token anchor output not zero."
        else
          pure valueTX
      | .other _ _ =>
        throw "TX output script is neither P2PKH nor token anchor.")
    tX.fee
  if !isCoinbase && !crypto.verifySignature (iDToken ++ tX.serializeUnsigned) tX.keyPublic tX.signature then
    throw "TX contains invalid signature."

end BTokenModel
