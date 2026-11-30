import BTokenModel.Block

namespace BTokenModel

def COUNT_BITS_INDEX_SEGMENT : Nat := 11
def COUNT_SEGMENTS : Nat := 2 ^ COUNT_BITS_INDEX_SEGMENT
def SHIFT_INDEX_SEGMENT : Nat := 16 - COUNT_BITS_INDEX_SEGMENT
def LENGTH_HASH160 : Nat := 20
def LENGTH_ACCOUNT : Nat := 36
def RENT_PER_BYTE : Int := 1
def RENT_SWEEP : Int := RENT_PER_BYTE * LENGTH_ACCOUNT

structure Account where
  iD : ByteArray
  heightAccountCreated : Nat
  nonce : Nat
  balance : Int

def getIndexSegment (iD : ByteArray) : Nat :=
  ((iD.data.getD 0 0).toNat * 256 + (iD.data.getD 1 0).toNat) / 2 ^ SHIFT_INDEX_SEGMENT

def getOffsetRent (indexSegment height : Nat) : Int :=
  RENT_SWEEP * ((height + COUNT_SEGMENTS - indexSegment) / COUNT_SEGMENTS : Nat)

def getAccountsSegment (accounts : List Account) (indexSegment : Nat) : List Account :=
  accounts.filter fun (account : Account) => getIndexSegment account.iD == indexSegment

def serializeAccounts (accounts : List Account) : ByteArray :=
  accounts.foldl
    (fun (bytes : ByteArray) (account : Account) =>
      bytes ++ account.iD ++ bytesLE 4 account.heightAccountCreated ++ bytesLE 4 account.nonce ++
        bytesLE 8 account.balance)
    (VarInt.getBytes accounts.length)

def isOrderedInSegment (accounts : List Account) (indexSegment : Nat) : Bool :=
  (accounts.all fun (account : Account) => getIndexSegment account.iD == indexSegment) &&
    (accounts.zip (accounts.drop 1)).all fun (pair : Account × Account) => isLessThan pair.1.iD pair.2.iD

def serializeSegment (accounts : List Account) (indexSegment : Nat) : Except String ByteArray := do
  let accounts := accounts.mergeSort fun (account1 account2 : Account) => !isLessThan account2.iD account1.iD
  if !isOrderedInSegment accounts indexSegment then
    throw s!"Accounts lie outside segment {indexSegment} or repeat an ID."
  pure (serializeAccounts accounts)

def parseAccount (bytes : List UInt8) : Option (Account × List UInt8) := do
  if bytes.length < LENGTH_HASH160 then
    none
  let (heightAccountCreated, rest) ← readLE 4 (bytes.drop LENGTH_HASH160)
  let (nonce, rest) ← readLE 4 rest
  let (balance, rest) ← readLE 8 rest
  pure
    ({ iD := (bytes.take LENGTH_HASH160).toByteArray
       heightAccountCreated := heightAccountCreated
       nonce := nonce
       balance := if balance < 2 ^ 63 then balance else (balance : Int) - Int.ofNat (2 ^ 64) },
      rest)

def parseSegment (segment : ByteArray) (indexSegment : Nat) : Option (List Account) := do
  let (countAccounts, bytes) ← VarInt.getInt segment.data.toList
  if bytes.length ≠ countAccounts * LENGTH_ACCOUNT then
    none
  let accounts ← parseAccounts countAccounts bytes
  if !isOrderedInSegment accounts indexSegment then
    none
  pure accounts
where
  parseAccounts : Nat → List UInt8 → Option (List Account)
    | 0, _ => some []
    | countAccounts + 1, bytes => do
      let (account, rest) ← parseAccount bytes
      let accounts ← parseAccounts countAccounts rest
      pure (account :: accounts)

def loadAccount (accounts : List Account) (iDAccount : ByteArray) (height : Nat) : Option Account :=
  (accounts.find? fun (account : Account) => bytesEqual account.iD iDAccount).map fun (account : Account) =>
    { account with balance := account.balance - getOffsetRent (getIndexSegment iDAccount) height }

def upsertAccount (account : Account) : List Account → List Account
  | [] => [account]
  | accountStored :: accounts =>
    if isLessThan account.iD accountStored.iD then account :: accountStored :: accounts
    else if bytesEqual account.iD accountStored.iD then account :: accounts
    else accountStored :: upsertAccount account accounts

def writeAccount (account : Account) (height : Nat) (state : List Account × List ByteArray) :
    List Account × List ByteArray :=
  (upsertAccount { account with balance := account.balance + getOffsetRent (getIndexSegment account.iD) height } state.1,
    account.iD :: state.2)

def Account.spendTX (account : Account) (tX : TXBToken) : Except String Account := do
  if account.balance = 0 then
    throw "Staged account referenced by TX is spent to zero and no longer exists."
  if account.heightAccountCreated ≠ tX.heightAccountCreated ∨ account.nonce ≠ tX.nonce then
    throw "Staged account referenced by TX has unequal nonce or heightAccountCreated."
  if account.balance < tX.getValueOutputs + tX.fee then
    throw "Staged account referenced by TX does not have enough fund."
  pure { account with nonce := account.nonce + 1, balance := account.balance - (tX.getValueOutputs + tX.fee) }

def changeBalance (iDAccount : ByteArray) (height : Nat) (valueChange : Int) (countAccountsMax : Option Nat)
    (state : List Account × List ByteArray) : Except String (List Account × List ByteArray) := do
  let indexSegment := getIndexSegment iDAccount
  let account : Account ←
    match loadAccount state.1 iDAccount height with
    | some account => pure account
    | none => do
      if let some countMax := countAccountsMax then
        if (getAccountsSegment state.1 indexSegment).length + 1 > countMax then
          throw s!"Account exceeds the limit of {countMax} accounts in segment {indexSegment}."
      pure { iD := iDAccount, heightAccountCreated := height, nonce := 0, balance := 0 }
  pure (writeAccount { account with balance := account.balance + valueChange } height state)

def creditOutput (height : Nat) (isSegmentApplied : Nat → Bool) (countAccountsMax : Option Nat)
    (state : List Account × List ByteArray) : TXOutput → Except String (List Account × List ByteArray)
  | .p2pkh value iDAccount =>
    if decide (value > 0) && isSegmentApplied (getIndexSegment iDAccount) then
      changeBalance iDAccount height value countAccountsMax state
    else
      pure state
  | _ => pure state

def insertTX (crypto : Crypto) (height : Nat) (isSegmentApplied : Nat → Bool) (countAccountsMax : Option Nat)
    (isCoinbase : Bool) (state : List Account × List ByteArray) (tX : TXBToken) :
    Except String (List Account × List ByteArray) := do
  if !tX.isLockTimeValid height then
    throw s!"Anchor TX with LockTime {tX.lockTime} is invalid at height {height}."
  let state ← tX.tXOutputs.foldlM (creditOutput height isSegmentApplied countAccountsMax) state
  let iDAccountSource := crypto.hash160 tX.keyPublic
  if isCoinbase || !isSegmentApplied (getIndexSegment iDAccountSource) then
    return state
  match loadAccount state.1 iDAccountSource height with
  | none => throw "Account not found in database."
  | some accountSource => do
    let accountSource ← accountSource.spendTX tX
    pure (writeAccount accountSource height state)

def sweep (accounts : List Account) (indexSegment height : Nat) : List Account × Int :=
  let offsetRent := getOffsetRent indexSegment height
  let rent := (getAccountsSegment accounts indexSegment).foldl
    (fun (rent : Int) (account : Account) =>
      if account.balance ≤ offsetRent then rent + account.balance - offsetRent + RENT_SWEEP else rent + RENT_SWEEP)
    0
  (accounts.filter (fun (account : Account) =>
      !(getIndexSegment account.iD == indexSegment && decide (account.balance ≤ offsetRent))),
    rent)

def computeCountAccountsMax (accounts : List Account) : Nat :=
  max (accounts.length * 5 / (4 * COUNT_SEGMENTS)) (accounts.length / COUNT_SEGMENTS + 100)

def finishBlock (accounts : List Account) (iDsWritten : List ByteArray) (height : Nat) : List Account :=
  accounts.filter fun (account : Account) =>
    !(iDsWritten.any (bytesEqual · account.iD) &&
      account.balance - getOffsetRent (getIndexSegment account.iD) height == 0)

def insertTXs (crypto : Crypto) (accounts : List Account) (block : Block) (isSegmentApplied : Nat → Bool)
    (isLimitChecked : Bool) : Except String (List Account × Int) := do
  let height := block.header.height
  let indexSegmentSweep := height % COUNT_SEGMENTS
  let (accounts, rent) :=
    if isSegmentApplied indexSegmentSweep then sweep accounts indexSegmentSweep height else (accounts, (0 : Int))
  let countAccountsMax := if isLimitChecked then some (computeCountAccountsMax accounts) else none
  let insertTXAtHeight := insertTX crypto height isSegmentApplied countAccountsMax
  let state ←
    match block.tXs with
    | [] => pure (accounts, ([] : List ByteArray))
    | coinbase :: tXs => do
      let state ← insertTXAtHeight true (accounts, []) coinbase
      tXs.foldlM (insertTXAtHeight false) state
  pure (finishBlock state.1 state.2 height, rent)

def getBlockReward (height : Nat) : Int :=
  let countHalvings := height / PERIOD_HALVENING_BLOCK_REWARD
  if countHalvings ≥ 64 then 0 else BLOCK_REWARD_INITIAL / Int.ofNat (2 ^ countHalvings)

def verifyCoinbase (block : Block) (rent : Int) : Except String Unit :=
  match block.tXs with
  | [] => throw "Block lacks coinbase transaction."
  | coinbase :: tXs => do
    let fee ← tXs.foldlM
      (fun (fee : Int) (tX : TXBToken) =>
        if tX.fee > SUPPLY_MAX - fee then
          throw "Fees of block exceed supply max."
        else
          pure (fee + tX.fee))
      0
    if getBlockReward block.header.height + fee + rent ≠ coinbase.getValueOutputs then
      throw "Output values of coinbase not equal to blockReward plus tx fees plus rent."

def verifyHashAccounts (crypto : Crypto) (accounts : List Account) (header : HeaderBToken) : Except String Unit := do
  let indexSegment := header.height % COUNT_SEGMENTS
  if !bytesEqual (crypto.sha256 (serializeAccounts (getAccountsSegment accounts indexSegment))) header.hashAccounts then
    throw s!"Hash of segment {indexSegment} not equal to HashAccounts of block."

def insertBlock (crypto : Crypto) (accounts : List Account) (block : Block) : Except String (List Account) := do
  let (accounts, rent) ← insertTXs crypto accounts block (fun _ => true) true
  verifyCoinbase block rent
  verifyHashAccounts crypto accounts block.header
  pure accounts

def isSegmentAppliedInstall (sweeps : List (ByteArray × Block)) (height indexSegment : Nat) : Bool :=
  match sweeps[indexSegment]? with
  | some (_, blockSweep) => decide (height > blockSweep.header.height)
  | none => false

def install (crypto : Crypto) (sweeps : List (ByteArray × Block)) : Except String (List Account) := do
  let segments ← sweeps.mapM fun (sweepDownload : ByteArray × Block) => do
    let (segment, blockSweep) := sweepDownload
    if !bytesEqual (crypto.sha256 segment) blockSweep.header.hashAccounts then
      throw "Segment does not match its HashAccounts."
    match parseSegment segment (blockSweep.header.height % COUNT_SEGMENTS) with
    | none => throw "Segment committed by block is invalid."
    | some accounts => pure accounts
  let isSegmentApplied := isSegmentAppliedInstall sweeps
  let blocksCarried :=
    ((sweeps.map Prod.snd).mergeSort fun (block1 block2 : Block) =>
      decide (block1.header.height ≤ block2.header.height)).drop 1
  blocksCarried.foldlM
    (fun (accounts : List Account) (blockCarried : Block) => do
      let (accounts, _) ← insertTXs crypto accounts blockCarried (isSegmentApplied blockCarried.header.height) false
      pure accounts)
    segments.flatten

def createHeaderRoot (crypto : Crypto) (iDToken : ByteArray) : HeaderBToken :=
  { version := 0
    hashPrevious := (List.replicate LENGTH_HASH256 (0 : UInt8)).toByteArray
    merkleRoot := (List.replicate LENGTH_HASH256 (0 : UInt8)).toByteArray
    hashAccounts := crypto.sha256 (serializeAccounts [])
    hashAnchors := computeHashAnchors crypto []
    nonce := ((readLE 4 iDToken.data.toList).map Prod.fst).getD 0
    height := 0 }

end BTokenModel
