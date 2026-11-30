namespace BTokenModel

structure Crypto where
  sha256 : ByteArray → ByteArray
  hash160 : ByteArray → ByteArray
  verifySignature : ByteArray → ByteArray → ByteArray → Bool

def Crypto.computeHash256 (crypto : Crypto) (data : ByteArray) : ByteArray :=
  crypto.sha256 (crypto.sha256 data)

end BTokenModel
