import BTokenModel.TX

namespace BTokenModel

structure HeaderBToken where
  version : Nat
  hashPrevious : ByteArray
  merkleRoot : ByteArray
  hashAccounts : ByteArray
  hashAnchors : ByteArray
  nonce : Nat
  height : Nat

def HeaderBToken.serialize (header : HeaderBToken) : ByteArray :=
  bytesLE 4 header.version ++ header.hashPrevious ++ header.merkleRoot ++ header.hashAccounts ++
    header.hashAnchors ++ bytesLE 4 header.nonce

def HeaderBToken.computeHash (header : HeaderBToken) (crypto : Crypto) : ByteArray :=
  crypto.computeHash256 header.serialize

structure Block where
  header : HeaderBToken
  tXs : List TXBToken

def computeMerkleRoot (crypto : Crypto) (hashesTX : List ByteArray) : ByteArray :=
  reduceLevels hashesTX.length hashesTX
where
  pairHashes : List ByteArray → List ByteArray
    | hash1 :: hash2 :: hashes => crypto.computeHash256 (hash1 ++ hash2) :: pairHashes hashes
    | [hash] => [crypto.computeHash256 (hash ++ hash)]
    | [] => []
  reduceLevels : Nat → List ByteArray → ByteArray
    | _, [] => ByteArray.empty
    | _, [hash] => hash
    | 0, hash :: _ => hash
    | countLevels + 1, hashes => reduceLevels countLevels (pairHashes hashes)

def enumerateAnchorsEligible (tXs : List TXBToken) (height : Nat) : List TXOutputTokenAnchor :=
  (tXs.filter fun (tX : TXBToken) => tX.lockTime + 1 == height).flatMap TXBToken.getTokenAnchors

def computeHashAnchors (crypto : Crypto) (anchors : List TXOutputTokenAnchor) : ByteArray :=
  crypto.sha256 (anchors.foldl (fun (bytes : ByteArray) (anchor : TXOutputTokenAnchor) => bytes ++ anchor.serializeData) ByteArray.empty)

def verifyBlock (crypto : Crypto) (iDToken : ByteArray) (block : Block) : Except String Unit :=
  match block.tXs with
  | [] => throw "Block lacks coinbase transaction."
  | coinbase :: tXs => do
    verifyTX crypto iDToken true coinbase
    let hashesTX ← tXs.foldlM
      (fun (hashesTX : List ByteArray) (tX : TXBToken) => do
        verifyTX crypto iDToken false tX
        let hashTX := tX.computeHash crypto
        if hashesTX.any (bytesEqual · hashTX) then
          throw "Block contains a transaction twice."
        pure (hashesTX ++ [hashTX]))
      [coinbase.computeHash crypto]
    if !bytesEqual block.header.merkleRoot (computeMerkleRoot crypto hashesTX) then
      throw "Header merkle root not equal to computed transactions merkle root."
    if !bytesEqual block.header.hashAnchors (computeHashAnchors crypto (enumerateAnchorsEligible block.tXs block.header.height)) then
      throw "HashAnchors of block not equal to the hash of its eligible anchors."

end BTokenModel
