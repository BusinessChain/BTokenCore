import BTokenModel.DatabaseAccounts

namespace BTokenModel

def LENGTH_PUBKEY_COMPRESSED : Nat := 33
def LENGTH_SCRIPT_P2PKH : Nat := 25

def toSigned (countBytes value : Nat) : Int :=
  if value < 2 ^ (8 * countBytes - 1) then value else (value : Int) - Int.ofNat (2 ^ (8 * countBytes))

def readBytes (count : Nat) (bytes : List UInt8) : Option (ByteArray × List UInt8) :=
  if bytes.length < count then none else some ((bytes.take count).toByteArray, bytes.drop count)

def parseHeader (bytes : List UInt8) (height : Nat) : Option (HeaderBToken × List UInt8) := do
  let (version, rest) ← readLE 4 bytes
  let (hashPrevious, rest) ← readBytes LENGTH_HASH256 rest
  let (merkleRoot, rest) ← readBytes LENGTH_HASH256 rest
  let (hashAccounts, rest) ← readBytes LENGTH_HASH256 rest
  let (hashAnchors, rest) ← readBytes LENGTH_HASH256 rest
  let (nonce, rest) ← readLE 4 rest
  pure ({ version, hashPrevious, merkleRoot, hashAccounts, hashAnchors, nonce, height }, rest)

def parseTXOutput (bytes : List UInt8) : Option (TXOutput × List UInt8) := do
  let (value, rest) ← readLE 8 bytes
  let value := toSigned 8 value
  let (lengthScript, rest) ← VarInt.getInt rest
  let (script, rest) ← readBytes lengthScript rest
  let scriptBytes := script.data.toList
  let tXOutput :=
    if lengthScript == LENGTH_SCRIPT_P2PKH && scriptBytes.take 3 == PREFIX_P2PKH.data.toList
        && scriptBytes.drop (LENGTH_SCRIPT_P2PKH - 2) == POSTFIX_P2PKH.data.toList then
      TXOutput.p2pkh value ((scriptBytes.drop 3).take LENGTH_HASH160).toByteArray
    else if lengthScript == LENGTH_SCRIPT_ANCHOR_TOKEN && scriptBytes.take 5 == PREFIX_ANCHOR_TOKEN.data.toList then
      TXOutput.tokenAnchor value
        { iDToken := ((scriptBytes.drop 5).take LENGTH_ID_TOKEN).toByteArray
          hashBlockReferenced := ((scriptBytes.drop (5 + LENGTH_ID_TOKEN)).take LENGTH_HASH256).toByteArray
          hashBlockPreviousReferenced := ((scriptBytes.drop (5 + LENGTH_ID_TOKEN + LENGTH_HASH256)).take LENGTH_HASH256).toByteArray }
    else
      TXOutput.other value script
  pure (tXOutput, rest)

def parseTX (isCoinbase : Bool) (bytes : List UInt8) : Option (TXBToken × List UInt8) := do
  let (keyPublic, rest) ← readBytes LENGTH_PUBKEY_COMPRESSED bytes
  let (heightAccountCreated, rest) ← readLE 4 rest
  let (nonce, rest) ← readLE 4 rest
  let (fee, rest) ← readLE 8 rest
  let (countOutputs, rest) ← VarInt.getInt rest
  let (tXOutputs, rest) ← parseOutputs countOutputs rest
  let (lockTime, rest) ← readLE 4 rest
  let (signature, rest) ←
    if isCoinbase then
      pure (ByteArray.empty, rest)
    else do
      let (lengthSignature, rest) ← readLE 1 rest
      readBytes lengthSignature rest
  pure ({ keyPublic, heightAccountCreated, nonce, fee := toSigned 8 fee, tXOutputs, lockTime, signature }, rest)
where
  parseOutputs : Nat → List UInt8 → Option (List TXOutput × List UInt8)
    | 0, bytes => some ([], bytes)
    | count + 1, bytes => do
      let (tXOutput, rest) ← parseTXOutput bytes
      let (tXOutputs, rest) ← parseOutputs count rest
      pure (tXOutput :: tXOutputs, rest)

def parseBlock (bytes : List UInt8) (height : Nat) : Option Block := do
  let (header, rest) ← parseHeader bytes height
  let (countTXs, rest) ← VarInt.getInt rest
  let tXs ← parseTXs countTXs true rest
  pure { header, tXs }
where
  parseTXs : Nat → Bool → List UInt8 → Option (List TXBToken)
    | 0, _, _ => some []
    | count + 1, isCoinbase, bytes => do
      let (tX, rest) ← parseTX isCoinbase bytes
      let tXs ← parseTXs count false rest
      pure (tX :: tXs)

def parseAccounts (bytes : List UInt8) : Option (List Account × List UInt8) := do
  let (countAccounts, rest) ← VarInt.getInt bytes
  loop countAccounts rest
where
  loop : Nat → List UInt8 → Option (List Account × List UInt8)
    | 0, bytes => some ([], bytes)
    | count + 1, bytes => do
      let (account, rest) ← parseAccount bytes
      let (accounts, rest) ← loop count rest
      pure (account :: accounts, rest)

end BTokenModel
