namespace BTokenCore;

internal class Wallet
{
  Dictionary<byte[], (string keyPrivateDecimal, byte[] keyPublic)> Keys = new(new EqualityComparerByteArray());


  internal Wallet(List<string> keysPrivateDecimal)
  {
    foreach (string keyPrivateDecimal in keysPrivateDecimal)
    {
      byte[] keyPublic = Crypto.GetKeyPublic(keyPrivateDecimal);

      Keys[Crypto.ComputeHash160(keyPublic)] = (keyPrivateDecimal, keyPublic);
    }
  }

  internal void AddKeys(Wallet wallet, IEnumerable<byte[]> hash160sKey)
  {
    foreach (byte[] hash160 in hash160sKey.Where(wallet.IsKeyOwned))
      Keys[hash160] = wallet.Keys[hash160];
  }

  internal void RemoveKeysExcept(HashSet<byte[]> hash160sKey)
  {
    foreach (byte[] hash160 in Keys.Keys.Where(h => !hash160sKey.Contains(h)).ToList())
      Keys.Remove(hash160);
  }

  internal bool IsKeyOwned(byte[] hash160)
  {
    return Keys.ContainsKey(hash160);
  }

  internal byte[] GetKeyPublic(byte[] hash160)
  {
    return Keys[hash160].keyPublic;
  }

  internal byte[] GetSignature(byte[] hash160, byte[] dataToBeSigned)
  {
    return Crypto.GetSignature(Keys[hash160].keyPrivateDecimal, dataToBeSigned);
  }
}
