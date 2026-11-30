namespace BTokenModel

def bytesEqual (bytes1 bytes2 : ByteArray) : Bool :=
  bytes1.data == bytes2.data

def isLessThan (bytes1 bytes2 : ByteArray) : Bool :=
  isLessThanList bytes1.data.toList bytes2.data.toList
where
  isLessThanList : List UInt8 → List UInt8 → Bool
    | [], [] => false
    | [], _ :: _ => true
    | _ :: _, [] => false
    | byte1 :: bytes1, byte2 :: bytes2 =>
      decide (byte1 < byte2) || (byte1 == byte2 && isLessThanList bytes1 bytes2)

def bytesLE (countBytes : Nat) (value : Int) : ByteArray :=
  let valueUnsigned := (value % Int.ofNat (2 ^ (8 * countBytes))).toNat
  ⟨((List.range countBytes).map fun i => (valueUnsigned / 2 ^ (8 * i)).toUInt8).toArray⟩

def readLE : Nat → List UInt8 → Option (Nat × List UInt8)
  | 0, bytes => some (0, bytes)
  | countBytes + 1, byte :: bytes =>
    match readLE countBytes bytes with
    | some (value, rest) => some (byte.toNat + 256 * value, rest)
    | none => none
  | _ + 1, [] => none

def VarInt.getBytes (value : Nat) : ByteArray :=
  if value < 0xFD then bytesLE 1 value
  else if value ≤ 0xFFFF then ByteArray.mk #[0xFD] ++ bytesLE 2 value
  else if value ≤ 0xFFFFFFFF then ByteArray.mk #[0xFE] ++ bytesLE 4 value
  else ByteArray.mk #[0xFF] ++ bytesLE 8 value

def VarInt.getInt (bytes : List UInt8) : Option (Nat × List UInt8) := do
  let (value, rest) ←
    match bytes with
    | [] => none
    | byteFirst :: rest =>
      if byteFirst < 0xFD then some (byteFirst.toNat, rest)
      else if byteFirst == 0xFD then readLE 2 rest
      else if byteFirst == 0xFE then readLE 4 rest
      else readLE 8 rest
  if value > 2147483647 then
    none
  pure (value, rest)

end BTokenModel
