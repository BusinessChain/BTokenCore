import BTokenModel.Proofs.Ledger
import BTokenModel.Parser

namespace BTokenModel

theorem readLE_bytes : ∀ (countBytes n : Nat) (rest : List UInt8),
    readLE countBytes (((List.range countBytes).map fun (i : Nat) => (n / 2 ^ (8 * i)).toUInt8) ++ rest) =
      some (n % 2 ^ (8 * countBytes), rest)
  | 0, n, rest => by simp [readLE, Nat.mod_one]
  | k + 1, n, rest => by
    rw [List.range_succ_eq_map]
    simp only [List.map_cons, List.map_map, List.cons_append, readLE]
    have pow8 : ∀ i : Nat, 2 ^ (8 * (i + 1)) = 256 * 2 ^ (8 * i) := fun i => by
      rw [Nat.mul_add, Nat.pow_add, Nat.mul_comm]
    have hshift : (List.map ((fun (i : Nat) => (n / 2 ^ (8 * i)).toUInt8) ∘ Nat.succ) (List.range k)) =
        List.map (fun (i : Nat) => ((n / 256) / 2 ^ (8 * i)).toUInt8) (List.range k) := by
      apply List.map_congr_left
      intro i _
      simp only [Function.comp, Nat.succ_eq_add_one, Nat.div_div_eq_div_mul, pow8]
    rw [hshift, readLE_bytes k (n / 256) rest]
    simp only [Option.some.injEq, Prod.mk.injEq, and_true]
    have h256 : 2 ^ (8 * (k + 1)) = 256 * 2 ^ (8 * k) := by
      rw [Nat.mul_add, Nat.pow_add, Nat.mul_comm]
    rw [h256, Nat.mod_mul]
    simp [Nat.toUInt8]

theorem bytesLE_data (countBytes : Nat) (value : Int) :
    (bytesLE countBytes value).data.toList =
      (List.range countBytes).map fun (i : Nat) =>
        ((value % Int.ofNat (2 ^ (8 * countBytes))).toNat / 2 ^ (8 * i)).toUInt8 := by
  simp [bytesLE]

theorem readLE_bytesLE_nat (countBytes n : Nat) (rest : List UInt8) (h : n < 2 ^ (8 * countBytes)) :
    readLE countBytes ((bytesLE countBytes n).data.toList ++ rest) = some (n, rest) := by
  rw [bytesLE_data, readLE_bytes]
  have : ((n : Int) % Int.ofNat (2 ^ (8 * countBytes))).toNat = n := by
    rw [Int.emod_eq_of_lt (by omega) (by exact Int.ofNat_lt.mpr h)]
    simp
  rw [this, Nat.mod_eq_of_lt h]

theorem readLE_bytesLE_int (value : Int) (rest : List UInt8)
    (h1 : -9223372036854775808 ≤ value) (h2 : value < 9223372036854775808) :
    ∃ balance, readLE 8 ((bytesLE 8 value).data.toList ++ rest) = some (balance, rest) ∧
      (if balance < 2 ^ 63 then (balance : Int) else (balance : Int) - Int.ofNat (2 ^ 64)) = value := by
  rw [bytesLE_data, readLE_bytes]
  refine ⟨_, rfl, ?_⟩
  have e64 : Int.ofNat (2 ^ (8 * 8)) = 18446744073709551616 := by decide
  have n64 : (2 : Nat) ^ (8 * 8) = 18446744073709551616 := by decide
  have n63 : (2 : Nat) ^ 63 = 9223372036854775808 := by decide
  simp only [e64, n64, n63]
  have hlt := Int.emod_lt_of_pos value (show (0 : Int) < 18446744073709551616 by decide)
  have hnn := Int.emod_nonneg value (show (18446744073709551616 : Int) ≠ 0 by decide)
  have hm : (value % 18446744073709551616).toNat % 18446744073709551616 = (value % 18446744073709551616).toNat := by
    apply Nat.mod_eq_of_lt; omega
  rw [hm]
  split <;> omega

theorem toByteArray_data_toList (a : ByteArray) : a.data.toList.toByteArray = a := by
  apply ByteArray.ext
  simp [List.data_toByteArray]

theorem bytesLE_one {n : Nat} (h : n < 256) : (bytesLE 1 n).data.toList = [n.toUInt8] := by
  rw [bytesLE_data]
  simp [Nat.toUInt8]
  congr 1
  omega

theorem varInt_roundTrip (n : Nat) (rest : List UInt8) (h : n ≤ 2147483647) :
    VarInt.getInt ((VarInt.getBytes n).data.toList ++ rest) = some (n, rest) := by
  unfold VarInt.getBytes
  by_cases h1 : n < 0xFD
  · simp only [h1, ite_true]
    rw [bytesLE_one (by omega)]
    have hb : (n.toUInt8 < 0xFD) = True := by
      simp [UInt8.lt_iff_toNat_lt, Nat.toUInt8, UInt8.toNat_ofNat]; omega
    have hn : n.toUInt8.toNat = n := by simp [Nat.toUInt8]; omega
    simp [VarInt.getInt, hb, hn]
    omega
  · by_cases h2 : n ≤ 0xFFFF
    · simp only [h1, h2, ite_true, ite_false, ByteArray.data_append]
      simp [VarInt.getInt, readLE_bytesLE_nat 2 n rest (by simp; omega)]
      omega
    · have h3 : n ≤ 0xFFFFFFFF := by omega
      simp only [h1, h2, h3, ite_true, ite_false, ByteArray.data_append]
      simp [VarInt.getInt, readLE_bytesLE_nat 4 n rest (by simp; omega)]
      omega

def Fits (account : Account) : Prop :=
  account.iD.size = LENGTH_HASH160 ∧ account.heightAccountCreated < 2 ^ 32 ∧ account.nonce < 2 ^ 32 ∧
    -9223372036854775808 ≤ account.balance ∧ account.balance < 9223372036854775808

def record (account : Account) : List UInt8 :=
  account.iD.data.toList ++ (bytesLE 4 account.heightAccountCreated).data.toList ++
    (bytesLE 4 account.nonce).data.toList ++ (bytesLE 8 account.balance).data.toList

theorem record_length (account : Account) (h : Fits account) : (record account).length = LENGTH_ACCOUNT := by
  have hs := h.1
  simp [record, bytesLE_data, LENGTH_ACCOUNT, LENGTH_HASH160] at *
  omega

theorem parseAccount_record (account : Account) (rest : List UInt8) (h : Fits account) :
    parseAccount (record account ++ rest) = some (account, rest) := by
  obtain ⟨hs, hc, hn, hb1, hb2⟩ := h
  obtain ⟨balance, hread, hval⟩ :=
    readLE_bytesLE_int account.balance rest hb1 hb2
  have hlen : account.iD.data.toList.length = LENGTH_HASH160 := by simpa using hs
  unfold parseAccount
  simp only [record, List.append_assoc]
  have htake : (account.iD.data.toList ++ ((bytesLE 4 account.heightAccountCreated).data.toList ++
      ((bytesLE 4 account.nonce).data.toList ++ ((bytesLE 8 account.balance).data.toList ++ rest)))).take LENGTH_HASH160 =
      account.iD.data.toList := by
    rw [List.take_append_of_le_length (by omega), List.take_of_length_le (by omega)]
  have hdrop : (account.iD.data.toList ++ ((bytesLE 4 account.heightAccountCreated).data.toList ++
      ((bytesLE 4 account.nonce).data.toList ++ ((bytesLE 8 account.balance).data.toList ++ rest)))).drop LENGTH_HASH160 =
      (bytesLE 4 account.heightAccountCreated).data.toList ++
        ((bytesLE 4 account.nonce).data.toList ++ ((bytesLE 8 account.balance).data.toList ++ rest)) := by
    rw [List.drop_append_of_le_length (by omega), List.drop_of_length_le (by omega)]
    simp
  rw [htake, hdrop]
  have r1 := readLE_bytesLE_nat 4 account.heightAccountCreated
    ((bytesLE 4 account.nonce).data.toList ++ ((bytesLE 8 account.balance).data.toList ++ rest)) (by simpa using hc)
  have r2 := readLE_bytesLE_nat 4 account.nonce ((bytesLE 8 account.balance).data.toList ++ rest) (by simpa using hn)
  simp [r1, r2, hread, toByteArray_data_toList]
  have hval' : (if balance < 9223372036854775808 then (balance : Int) else (balance : Int) - 18446744073709551616) =
      account.balance := by
    have e1 : (2 : Nat) ^ 63 = 9223372036854775808 := by decide
    have e2 : Int.ofNat (2 ^ 64) = 18446744073709551616 := by decide
    rw [e1, e2] at hval; exact hval
  refine ⟨by omega, ?_⟩
  rw [hval']

theorem serializeAccounts_data (accounts : List Account) :
    (serializeAccounts accounts).data.toList =
      (VarInt.getBytes accounts.length).data.toList ++ accounts.flatMap record := by
  unfold serializeAccounts
  generalize VarInt.getBytes accounts.length = init
  induction accounts generalizing init with
  | nil => simp
  | cons a l ih =>
    simp only [List.foldl_cons, List.flatMap_cons]
    rw [ih]
    simp [ByteArray.data_append, record, List.append_assoc]

theorem parseAccounts_records : ∀ (accounts : List Account), (∀ a ∈ accounts, Fits a) →
    parseSegment.parseAccounts accounts.length (accounts.flatMap record) = some accounts
  | [], _ => rfl
  | a :: l, h => by
    simp only [List.length_cons, List.flatMap_cons, parseSegment.parseAccounts]
    rw [parseAccount_record a _ (h a List.mem_cons_self)]
    simp [parseAccounts_records l (fun x hx => h x (List.mem_cons_of_mem _ hx))]

theorem flatMap_record_length : ∀ (accounts : List Account), (∀ a ∈ accounts, Fits a) →
    (accounts.flatMap record).length = accounts.length * LENGTH_ACCOUNT
  | [], _ => rfl
  | a :: l, h => by
    simp only [List.flatMap_cons, List.length_append, List.length_cons]
    rw [record_length a (h a List.mem_cons_self), flatMap_record_length l (fun x hx => h x (List.mem_cons_of_mem _ hx))]
    rw [Nat.add_mul, Nat.one_mul, Nat.add_comm]

theorem zip_drop_of_sorted : ∀ (accounts : List Account), Sorted accounts →
    ((accounts.zip (accounts.drop 1)).all fun (pair : Account × Account) => isLessThan pair.1.iD pair.2.iD) = true
  | [], _ => rfl
  | [_], _ => rfl
  | a :: b :: l, h => by
    simp only [Sorted, List.pairwise_cons, List.mem_cons] at h
    have hab : isLessThan a.iD b.iD = true := h.1 b (Or.inl rfl)
    have ih := zip_drop_of_sorted (b :: l) (by simp only [Sorted, List.pairwise_cons]; exact h.2)
    simp only [List.drop_succ_cons, List.drop_zero, List.zip_cons_cons, List.all_cons, hab, Bool.true_and]
    simpa using ih

theorem parseSegment_serialize (accounts : List Account) (indexSegment : Nat) (hs : Sorted accounts)
    (hfit : ∀ a ∈ accounts, Fits a) (hidx : ∀ a ∈ accounts, getIndexSegment a.iD = indexSegment)
    (hlen : accounts.length ≤ 2147483647) :
    parseSegment (serializeAccounts accounts) indexSegment = some accounts := by
  unfold parseSegment
  rw [serializeAccounts_data, varInt_roundTrip _ _ hlen]
  have hl := flatMap_record_length accounts hfit
  have hall : (accounts.all fun (account : Account) => getIndexSegment account.iD == indexSegment) = true := by
    simp only [List.all_eq_true, beq_iff_eq]; exact hidx
  have hord : isOrderedInSegment accounts indexSegment = true := by
    simp only [isOrderedInSegment, hall, zip_drop_of_sorted accounts hs, Bool.and_self]
  simp [hl, parseAccounts_records accounts hfit, hord]

theorem sorted_of_zip_drop : ∀ (accounts : List Account),
    ((accounts.zip (accounts.drop 1)).all fun (pair : Account × Account) => isLessThan pair.1.iD pair.2.iD) = true →
      Sorted accounts
  | [], _ => List.Pairwise.nil
  | [_], _ => List.pairwise_singleton _ _
  | a :: b :: l, h => by
    simp only [List.drop_succ_cons, List.drop_zero, List.zip_cons_cons, List.all_cons, Bool.and_eq_true] at h
    have hbl : Sorted (b :: l) := sorted_of_zip_drop (b :: l) (by simpa using h.2)
    refine List.pairwise_cons.mpr ⟨fun c hc => ?_, hbl⟩
    rcases List.mem_cons.mp hc with rfl | hc
    · exact h.1
    · exact isLessThan_trans h.1 (List.rel_of_pairwise_cons hbl hc)

theorem parseSegment_serializeSegment {accounts : List Account} {indexSegment : Nat} {segment : ByteArray}
    (hfit : ∀ a ∈ accounts, Fits a) (hlen : accounts.length ≤ 2147483647)
    (h : serializeSegment accounts indexSegment = .ok segment) :
    (parseSegment segment indexSegment).isSome = true := by
  unfold serializeSegment at h
  generalize hsorted : accounts.mergeSort (fun (account1 account2 : Account) => !isLessThan account2.iD account1.iD) = sorted at h
  by_cases hord : isOrderedInSegment sorted indexSegment = true
  · simp only [hord, Bool.not_true] at h
    cases h
    have hmem : ∀ a, a ∈ sorted ↔ a ∈ accounts := fun a => by rw [← hsorted]; exact List.mem_mergeSort
    have hl : sorted.length = accounts.length := by rw [← hsorted]; exact List.length_mergeSort _
    simp only [isOrderedInSegment, Bool.and_eq_true, List.all_eq_true, beq_iff_eq] at hord
    rw [parseSegment_serialize sorted indexSegment (sorted_of_zip_drop sorted (List.all_eq_true.mpr hord.2))
      (fun a ha => hfit a ((hmem a).mp ha)) hord.1 (by omega)]
    rfl
  · simp only [hord] at h
    cases h

theorem readLE_lt : ∀ {countBytes : Nat} {bytes rest : List UInt8} {value : Nat},
    readLE countBytes bytes = some (value, rest) → value < 2 ^ (8 * countBytes)
  | 0, _, _, _, h => by simp [readLE] at h; omega
  | k + 1, byte :: bytes, rest, value, h => by
    cases hr : readLE k bytes with
    | none => simp [readLE, hr] at h
    | some p =>
      obtain ⟨v, r⟩ := p
      simp [readLE, hr] at h
      have hv := readLE_lt hr
      have hb := byte.toNat_lt
      have hp : 2 ^ (8 * (k + 1)) = 256 * 2 ^ (8 * k) := by rw [Nat.mul_add, Nat.pow_add, Nat.mul_comm]
      omega
  | _ + 1, [], _, _, h => by simp [readLE] at h

theorem parseAccount_fits {bytes rest : List UInt8} {account : Account} (h : parseAccount bytes = some (account, rest)) :
    Fits account := by
  unfold parseAccount at h
  by_cases hl : bytes.length < LENGTH_HASH160
  · simp [hl] at h
  · cases h1 : readLE 4 (bytes.drop LENGTH_HASH160) with
    | none => simp [hl, h1] at h
    | some p1 =>
      obtain ⟨heightAccountCreated, r1⟩ := p1
      cases h2 : readLE 4 r1 with
      | none => simp [hl, h1, h2] at h
      | some p2 =>
        obtain ⟨nonce, r2⟩ := p2
        cases h3 : readLE 8 r2 with
        | none => simp [hl, h1, h2, h3] at h
        | some p3 =>
          obtain ⟨balance, r3⟩ := p3
          simp [hl, h1, h2, h3] at h
          obtain ⟨rfl, -⟩ := h
          have b1 := readLE_lt h1
          have b2 := readLE_lt h2
          have b3 := readLE_lt h3
          refine ⟨?_, b1, b2, ?_, ?_⟩
          · simp [LENGTH_HASH160] at hl ⊢; omega
          · dsimp only; split <;> omega
          · dsimp only; split <;> omega

theorem parseAccounts_loop_fits : ∀ {count : Nat} {bytes rest : List UInt8} {accounts : List Account},
    parseAccounts.loop count bytes = some (accounts, rest) → accounts.length = count ∧ ∀ a ∈ accounts, Fits a
  | 0, _, _, _, h => by
    simp [parseAccounts.loop] at h
    obtain ⟨rfl, -⟩ := h
    simp
  | k + 1, bytes, rest, accounts, h => by
    cases h1 : parseAccount bytes with
    | none => simp [parseAccounts.loop, h1] at h
    | some p1 =>
      obtain ⟨account, r1⟩ := p1
      cases h2 : parseAccounts.loop k r1 with
      | none => simp [parseAccounts.loop, h1, h2] at h
      | some p2 =>
        obtain ⟨accountsRest, r2⟩ := p2
        simp [parseAccounts.loop, h1, h2] at h
        obtain ⟨rfl, -⟩ := h
        obtain ⟨hl, hf⟩ := parseAccounts_loop_fits h2
        refine ⟨by simp [hl], fun a ha => ?_⟩
        rcases List.mem_cons.mp ha with rfl | ha
        · exact parseAccount_fits h1
        · exact hf a ha

theorem varInt_le {bytes rest : List UInt8} {value : Nat} (h : VarInt.getInt bytes = some (value, rest)) :
    value ≤ 2147483647 := by
  have hbound : ∀ (read : Option (Nat × List UInt8)),
      (read.bind fun (pair : Nat × List UInt8) =>
        if pair.1 > 2147483647 then none.bind fun (_ : Unit) => some (pair.1, pair.2) else some (pair.1, pair.2)) =
          some (value, rest) → value ≤ 2147483647 := by
    intro read hread
    cases read with
    | none => simp at hread
    | some pair => simp at hread; omega
  unfold VarInt.getInt at h
  cases bytes with
  | nil => simp at h
  | cons byteFirst bytes =>
    simp only at h
    repeat' (split at h)
    all_goals exact hbound _ h

theorem parseAccounts_fits {bytes rest : List UInt8} {accounts : List Account}
    (h : parseAccounts bytes = some (accounts, rest)) :
    (∀ a ∈ accounts, Fits a) ∧ accounts.length ≤ 2147483647 := by
  unfold parseAccounts at h
  cases h1 : VarInt.getInt bytes with
  | none => simp [h1] at h
  | some p =>
    obtain ⟨count, r⟩ := p
    simp [h1] at h
    obtain ⟨hl, hf⟩ := parseAccounts_loop_fits h
    exact ⟨hf, hl ▸ varInt_le h1⟩

theorem serializeSegment_passes_check {bytes rest : List UInt8} {accounts : List Account}
    {indexSegment : Nat} {segment : ByteArray} (hp : parseAccounts bytes = some (accounts, rest))
    (h : serializeSegment accounts indexSegment = .ok segment) :
    (parseSegment segment indexSegment).isSome = true :=
  parseSegment_serializeSegment (parseAccounts_fits hp).1 (parseAccounts_fits hp).2 h

def seg (accounts : List Account) (indexSegment : Nat) : List Account :=
  getAccountsSegment accounts indexSegment

theorem seg_filter (accounts : List Account) (q : Account → Bool) (j : Nat) :
    seg (accounts.filter q) j = (seg accounts j).filter q := by
  simp only [seg, getAccountsSegment, List.filter_filter, Bool.and_comm]

theorem sorted_seg {accounts : List Account} (hs : Sorted accounts) (j : Nat) : Sorted (seg accounts j) :=
  sorted_filter _ hs

theorem findAccount_seg (accounts : List Account) (iD : ByteArray) :
    findAccount accounts iD = findAccount (seg accounts (getIndexSegment iD)) iD := by
  simp only [findAccount, seg, getAccountsSegment, List.find?_filter]
  induction accounts with
  | nil => rfl
  | cons a l ih =>
    simp only [List.find?_cons]
    by_cases h : bytesEqual a.iD iD = true
    · have e := (bytesEqual_iff _ _).mp h
      subst e
      simp [(bytesEqual_iff a.iD a.iD).mpr rfl]
    · simp only [Bool.not_eq_true] at h
      simp [h, ih]

theorem loadAccount_seg_eq {l1 l2 : List Account} {iD : ByteArray} (height : Nat)
    (h : seg l1 (getIndexSegment iD) = seg l2 (getIndexSegment iD)) :
    loadAccount l1 iD height = loadAccount l2 iD height := by
  rw [loadAccount_eq, loadAccount_eq, findAccount_seg l1, findAccount_seg l2, h]

theorem upsertAccount_of_lt {account : Account} : ∀ {accounts : List Account},
    (∀ x ∈ accounts, isLessThan account.iD x.iD = true) → upsertAccount account accounts = account :: accounts
  | [], _ => rfl
  | x :: l, h => by simp [upsertAccount, h x List.mem_cons_self]

theorem seg_upsertAccount {account : Account} {accounts : List Account} (hs : Sorted accounts) (j : Nat) :
    seg (upsertAccount account accounts) j =
      if getIndexSegment account.iD = j then upsertAccount account (seg accounts j) else seg accounts j := by
  induction accounts with
  | nil => by_cases hj : getIndexSegment account.iD = j <;> simp [upsertAccount, seg, getAccountsSegment, hj]
  | cons head tail ih =>
    simp only [Sorted, List.pairwise_cons] at hs
    have ih := ih hs.2
    simp only [upsertAccount]
    split
    · rename_i hlt
      have hall : ∀ x ∈ seg tail j, isLessThan account.iD x.iD = true := fun x hx =>
        isLessThan_trans hlt (hs.1 x (List.mem_filter.mp hx).1)
      by_cases hj : getIndexSegment account.iD = j <;> by_cases hh : getIndexSegment head.iD = j
      · simp only [seg, getAccountsSegment] at hall ⊢
        simp [hj, hh, upsertAccount, hlt]
      · simp only [seg, getAccountsSegment] at hall ⊢
        simp [hj, hh]
        exact (upsertAccount_of_lt hall).symm
      · simp [seg, getAccountsSegment, hj, hh]
      · simp [seg, getAccountsSegment, hj, hh]
    · split
      · rename_i _ heq
        have heq := (bytesEqual_iff _ _).mp heq
        by_cases hj : getIndexSegment account.iD = j
        · have hh : getIndexSegment head.iD = j := by rw [← heq]; exact hj
          simp [seg, getAccountsSegment, hh, upsertAccount, heq, isLessThan_irrefl,
            (bytesEqual_iff _ _).mpr rfl]
        · have hh : ¬ getIndexSegment head.iD = j := by rw [← heq]; exact hj
          simp [seg, getAccountsSegment, hj, hh]
      · rename_i hlt hne
        have hgt : isLessThan head.iD account.iD = true :=
          isLessThan_total (by simpa using hlt) (fun e => hne ((bytesEqual_iff _ _).mpr e))
        by_cases hh : getIndexSegment head.iD = j
        · by_cases hj : getIndexSegment account.iD = j
          · simp only [seg, getAccountsSegment] at ih ⊢
            simp [hh, hj] at ih ⊢
            rw [ih]
            simp [upsertAccount, hlt, hne]
          · simp only [seg, getAccountsSegment] at ih ⊢
            simp [hh, hj] at ih ⊢
            exact ih
        · simp only [seg, getAccountsSegment] at ih ⊢
          simp [hh] at ih ⊢
          exact ih

theorem seg_writeAccount {account : Account} {height : Nat} {state : List Account × List ByteArray}
    (hs : Sorted state.1) (j : Nat) :
    seg (writeAccount account height state).1 j =
      if getIndexSegment account.iD = j then upsertAccount (storedOf height account) (seg state.1 j)
      else seg state.1 j := by
  simp only [writeAccount]
  rw [seg_upsertAccount hs]
  rfl

theorem eq_of_seg_eq {l1 l2 : List Account} (hs1 : Sorted l1) (hs2 : Sorted l2)
    (h : ∀ j, seg l1 j = seg l2 j) : l1 = l2 := by
  have nodup : ∀ {l : List Account}, Sorted l → l.Nodup := fun hs =>
    hs.imp fun {a b} hab e => by rw [e] at hab; simp [isLessThan_irrefl] at hab
  have hmem : ∀ a, a ∈ l1 ↔ a ∈ l2 := by
    intro a
    have e := h (getIndexSegment a.iD)
    constructor
    · intro ha
      have : a ∈ seg l1 (getIndexSegment a.iD) := List.mem_filter.mpr ⟨ha, by simp⟩
      rw [e] at this; exact (List.mem_filter.mp this).1
    · intro ha
      have : a ∈ seg l2 (getIndexSegment a.iD) := List.mem_filter.mpr ⟨ha, by simp⟩
      rw [← e] at this; exact (List.mem_filter.mp this).1
  have hperm := (List.perm_ext_iff_of_nodup (nodup hs1) (nodup hs2)).mpr hmem
  apply List.Perm.eq_of_pairwise _ hs1 hs2 hperm
  intro a b _ _ hab hba
  exact absurd (isLessThan_trans hab hba) (by simp [isLessThan_irrefl])

theorem isLessThan_of_index {x y : ByteArray} (hx : x.size = LENGTH_HASH160) (hy : y.size = LENGTH_HASH160)
    (h : getIndexSegment x < getIndexSegment y) : isLessThan x y = true := by
  have hx2 : 2 ≤ x.data.toList.length := by simp [hx, LENGTH_HASH160]
  have hy2 : 2 ≤ y.data.toList.length := by simp [hy, LENGTH_HASH160]
  obtain ⟨x0, x1, xr, hxl⟩ : ∃ x0 x1 xr, x.data.toList = x0 :: x1 :: xr := by
    match hm : x.data.toList, hx2 with
    | x0 :: x1 :: xr, _ => exact ⟨x0, x1, xr, rfl⟩
  obtain ⟨y0, y1, yr, hyl⟩ : ∃ y0 y1 yr, y.data.toList = y0 :: y1 :: yr := by
    match hm : y.data.toList, hy2 with
    | y0 :: y1 :: yr, _ => exact ⟨y0, y1, yr, rfl⟩
  have gx0 : x.data.getD 0 0 = x0 := by
    rw [Array.getD_eq_getD_getElem?, ← Array.getElem?_toList, hxl]; rfl
  have gx1 : x.data.getD 1 0 = x1 := by
    rw [Array.getD_eq_getD_getElem?, ← Array.getElem?_toList, hxl]; rfl
  have gy0 : y.data.getD 0 0 = y0 := by
    rw [Array.getD_eq_getD_getElem?, ← Array.getElem?_toList, hyl]; rfl
  have gy1 : y.data.getD 1 0 = y1 := by
    rw [Array.getD_eq_getD_getElem?, ← Array.getElem?_toList, hyl]; rfl
  simp only [getIndexSegment, gx0, gx1, gy0, gy1, SHIFT_INDEX_SEGMENT, COUNT_BITS_INDEX_SEGMENT] at h
  simp at h
  have b0 := x0.toNat_lt; have b1 := x1.toNat_lt; have c0 := y0.toNat_lt; have c1 := y1.toNat_lt
  simp only [isLessThan, hxl, hyl, isLessThan.isLessThanList, Bool.or_eq_true, decide_eq_true_eq,
    Bool.and_eq_true, beq_iff_eq]
  by_cases e0 : x0 = y0
  · subst e0
    right; refine ⟨rfl, ?_⟩
    left
    simp [UInt8.lt_iff_toNat_lt]
    omega
  · left
    have : x0.toNat ≠ y0.toNat := fun e => e0 (UInt8.toNat_inj.mp e)
    simp [UInt8.lt_iff_toNat_lt]
    omega

def changeAccount (loaded : Option Account) (iD : ByteArray) (height : Nat) (value : Int) : Account :=
  match loaded with
  | some a => { a with balance := a.balance + value }
  | none => { iD := iD, heightAccountCreated := height, nonce := 0, balance := 0 + value }

theorem changeAccount_iD (accounts : List Account) (iD : ByteArray) (height : Nat) (value : Int) :
    (changeAccount (loadAccount accounts iD height) iD height value).iD = iD := by
  rw [loadAccount_eq]
  cases hf : findAccount accounts iD with
  | none => rfl
  | some a => simp [changeAccount, findAccount_iD hf]

theorem changeBalance_eq {iD : ByteArray} {height : Nat} {value : Int} {countMax : Option Nat}
    {state state' : List Account × List ByteArray} (h : changeBalance iD height value countMax state = .ok state') :
    state' = writeAccount (changeAccount (loadAccount state.1 iD height) iD height value) height state := by
  unfold changeBalance at h
  cases hl : loadAccount state.1 iD height with
  | some a =>
    simp [hl, bind, Except.bind, pure, Except.pure] at h
    simp [changeAccount, h]
  | none =>
    simp [hl, bind, Except.bind, pure, Except.pure] at h
    split at h
    · split at h
      · simp at h
      · simp at h; simp [changeAccount, h]
    · simp at h; simp [changeAccount, h]

theorem changeBalance_none (iD : ByteArray) (height : Nat) (value : Int) (state : List Account × List ByteArray) :
    changeBalance iD height value none state =
      .ok (writeAccount (changeAccount (loadAccount state.1 iD height) iD height value) height state) := by
  unfold changeBalance
  cases hl : loadAccount state.1 iD height with
  | some a => simp [bind, Except.bind, pure, Except.pure, changeAccount]
  | none => simp [bind, Except.bind, pure, Except.pure, changeAccount]

def Sim (p : Nat → Bool) (r t : List Account × List ByteArray) : Prop :=
  Sorted r.1 ∧ Sorted t.1 ∧ (∀ j, p j = true → seg r.1 j = seg t.1 j) ∧
    (∀ iD, p (getIndexSegment iD) = true → (iD ∈ t.2 ↔ iD ∈ r.2)) ∧ (∀ iD ∈ t.2, p (getIndexSegment iD) = true)

def Frame (p : Nat → Bool) (t0 t : List Account) : Prop :=
  ∀ j, p j = false → seg t j = seg t0 j

theorem frame_refl (p : Nat → Bool) (t : List Account) : Frame p t t := fun _ _ => rfl

theorem frame_trans {p : Nat → Bool} {t0 t1 t2 : List Account} (h1 : Frame p t0 t1) (h2 : Frame p t1 t2) :
    Frame p t0 t2 := fun j hj => (h2 j hj).trans (h1 j hj)

theorem sim_write_both {p : Nat → Bool} {r t : List Account × List ByteArray} {account : Account} {height : Nat}
    (hsim : Sim p r t) (hp : p (getIndexSegment account.iD) = true) :
    Sim p (writeAccount account height r) (writeAccount account height t) ∧
      Frame p t.1 (writeAccount account height t).1 := by
  obtain ⟨hr, ht, hseg, hmem, hall⟩ := hsim
  refine ⟨⟨(writeAccount_spec hr).1, (writeAccount_spec ht).1, ?_, ?_, ?_⟩, ?_⟩
  · intro j hj
    rw [seg_writeAccount hr, seg_writeAccount ht, hseg j hj]
  · intro iD hi
    simp only [writeAccount, List.mem_cons]
    rw [hmem iD hi]
  · intro iD hi
    simp only [writeAccount, List.mem_cons] at hi
    rcases hi with rfl | hi
    · exact hp
    · exact hall iD hi
  · intro j hj
    rw [seg_writeAccount ht]
    have : getIndexSegment account.iD ≠ j := fun e => by rw [e] at hp; simp [hp] at hj
    simp [this]

theorem sim_write_replay {p : Nat → Bool} {r t : List Account × List ByteArray} {account : Account} {height : Nat}
    (hsim : Sim p r t) (hp : p (getIndexSegment account.iD) = false) :
    Sim p (writeAccount account height r) t := by
  obtain ⟨hr, ht, hseg, hmem, hall⟩ := hsim
  refine ⟨(writeAccount_spec hr).1, ht, ?_, ?_, hall⟩
  · intro j hj
    rw [seg_writeAccount hr]
    have : getIndexSegment account.iD ≠ j := fun e => by rw [e] at hp; simp [hp] at hj
    simp [this, hseg j hj]
  · intro iD hi
    simp only [writeAccount, List.mem_cons]
    rw [hmem iD hi]
    constructor
    · exact Or.inr
    · intro h
      rcases h with rfl | h
      · rw [hp] at hi; simp at hi
      · exact h

theorem creditOutput_sim {p : Nat → Bool} {height : Nat} {countMax : Option Nat}
    {r r' t : List Account × List ByteArray} {tXOutput : TXOutput} (hsim : Sim p r t)
    (h : creditOutput height (fun _ => true) countMax r tXOutput = .ok r') :
    ∃ t', creditOutput height p none t tXOutput = .ok t' ∧ Sim p r' t' ∧ Frame p t.1 t'.1 := by
  cases tXOutput with
  | p2pkh value iD =>
    simp only [creditOutput, Bool.and_true] at h ⊢
    by_cases hv : value > 0
    · simp only [hv, decide_true, ite_true] at h
      have hr := changeBalance_eq h
      subst hr
      by_cases hp : p (getIndexSegment iD) = true
      · simp only [hv, decide_true, hp, Bool.and_self, ite_true]
        rw [changeBalance_none]
        refine ⟨_, rfl, ?_⟩
        have hl : loadAccount t.1 iD height = loadAccount r.1 iD height :=
          loadAccount_seg_eq height (hsim.2.2.1 _ hp).symm
        rw [hl]
        exact sim_write_both hsim (by rw [changeAccount_iD]; exact hp)
      · simp only [Bool.not_eq_true] at hp
        simp only [hv, decide_true, hp, Bool.and_false]
        exact ⟨t, rfl, sim_write_replay hsim (by rw [changeAccount_iD]; exact hp), frame_refl _ _⟩
    · simp [hv, pure, Except.pure] at h ⊢
      subst h
      exact ⟨hsim, frame_refl _ _⟩
  | tokenAnchor value anchor =>
    simp [creditOutput, pure, Except.pure] at h ⊢
    subst h
    exact ⟨hsim, frame_refl _ _⟩
  | other value script =>
    simp [creditOutput, pure, Except.pure] at h ⊢
    subst h
    exact ⟨hsim, frame_refl _ _⟩

theorem credits_sim {p : Nat → Bool} {height : Nat} {countMax : Option Nat} :
    ∀ (outputs : List TXOutput) {r r' t : List Account × List ByteArray}, Sim p r t →
      outputs.foldlM (creditOutput height (fun _ => true) countMax) r = .ok r' →
      ∃ t', outputs.foldlM (creditOutput height p none) t = .ok t' ∧ Sim p r' t' ∧ Frame p t.1 t'.1
  | [], r, r', t, hsim, h => by
    simp [List.foldlM, pure, Except.pure] at h
    subst h
    exact ⟨t, rfl, hsim, frame_refl _ _⟩
  | o :: outputs, r, r', t, hsim, h => by
    simp only [List.foldlM_cons] at h
    obtain ⟨mid, hmid, hrest⟩ := bind_eq_ok.mp h
    obtain ⟨t1, ht1, hs1, hf1⟩ := creditOutput_sim hsim hmid
    obtain ⟨t2, ht2, hs2, hf2⟩ := credits_sim outputs hs1 hrest
    refine ⟨t2, ?_, hs2, frame_trans hf1 hf2⟩
    simp only [List.foldlM_cons, ht1, bind, Except.bind]
    exact ht2

theorem loadAccount_iD {accounts : List Account} {iD : ByteArray} {height : Nat} {acc : Account}
    (h : loadAccount accounts iD height = some acc) : acc.iD = iD := by
  rw [loadAccount_eq] at h
  cases hf : findAccount accounts iD with
  | none => simp [hf] at h
  | some a => simp [hf] at h; subst h; simpa using findAccount_iD hf

theorem insertTX_parts {crypto : Crypto} {height : Nat} {p : Nat → Bool} {countMax : Option Nat} {isCoinbase : Bool}
    {state state' : List Account × List ByteArray} {tX : TXBToken}
    (h : insertTX crypto height p countMax isCoinbase state tX = .ok state') :
    tX.isLockTimeValid height = true ∧ ∃ mid, tX.tXOutputs.foldlM (creditOutput height p countMax) state = .ok mid ∧
      ((isCoinbase || !p (getIndexSegment (crypto.hash160 tX.keyPublic))) = true → state' = mid) ∧
      ((isCoinbase || !p (getIndexSegment (crypto.hash160 tX.keyPublic))) = false →
        ∃ acc a', loadAccount mid.1 (crypto.hash160 tX.keyPublic) height = some acc ∧ acc.spendTX tX = .ok a' ∧
          state' = writeAccount a' height mid) := by
  unfold insertTX at h
  by_cases hl : tX.isLockTimeValid height = true
  · simp [hl, bind, Except.bind] at h
    refine ⟨hl, ?_⟩
    cases hf : tX.tXOutputs.foldlM (creditOutput height p countMax) state with
    | error e => simp [hf] at h
    | ok mid =>
      simp [hf] at h
      refine ⟨mid, rfl, ?_, ?_⟩
      · intro hc
        simp only [Bool.or_eq_true, Bool.not_eq_true'] at hc
        rcases hc with hc | hc
        · simp [hc, pure, Except.pure] at h; exact h.symm
        · simp [hc, pure, Except.pure] at h; exact h.symm
      · intro hc
        simp only [Bool.or_eq_false_iff, Bool.not_eq_false'] at hc
        simp [hc.1, hc.2] at h
        cases hla : loadAccount mid.1 (crypto.hash160 tX.keyPublic) height with
        | none => simp [hla] at h
        | some acc =>
          simp [hla] at h
          cases hsp : acc.spendTX tX with
          | error e => simp [hsp] at h
          | ok a' =>
            simp [hsp, pure, Except.pure] at h
            exact ⟨acc, a', rfl, hsp, h.symm⟩
  · simp [hl, bind, Except.bind] at h

theorem insertTX_of_skip {crypto : Crypto} {height : Nat} {p : Nat → Bool} {countMax : Option Nat}
    {isCoinbase : Bool} {state mid : List Account × List ByteArray} {tX : TXBToken}
    (hl : tX.isLockTimeValid height = true)
    (hf : tX.tXOutputs.foldlM (creditOutput height p countMax) state = .ok mid)
    (hc : (isCoinbase || !p (getIndexSegment (crypto.hash160 tX.keyPublic))) = true) :
    insertTX crypto height p countMax isCoinbase state tX = .ok mid := by
  unfold insertTX
  simp only [Bool.or_eq_true, Bool.not_eq_true'] at hc
  rcases hc with hc | hc
  · simp [hl, hf, hc, bind, Except.bind, pure, Except.pure]
  · simp [hl, hf, hc, bind, Except.bind, pure, Except.pure]

theorem insertTX_of_spend {crypto : Crypto} {height : Nat} {p : Nat → Bool} {countMax : Option Nat}
    {isCoinbase : Bool} {state mid : List Account × List ByteArray} {tX : TXBToken} {acc a' : Account}
    (hl : tX.isLockTimeValid height = true)
    (hf : tX.tXOutputs.foldlM (creditOutput height p countMax) state = .ok mid)
    (hc : (isCoinbase || !p (getIndexSegment (crypto.hash160 tX.keyPublic))) = false)
    (hla : loadAccount mid.1 (crypto.hash160 tX.keyPublic) height = some acc) (hsp : acc.spendTX tX = .ok a') :
    insertTX crypto height p countMax isCoinbase state tX = .ok (writeAccount a' height mid) := by
  unfold insertTX
  simp only [Bool.or_eq_false_iff, Bool.not_eq_false'] at hc
  simp [hl, hf, hc.1, hc.2, hla, hsp, bind, Except.bind, pure, Except.pure]

theorem insertTX_sim {crypto : Crypto} {p : Nat → Bool} {height : Nat} {countMax : Option Nat} {isCoinbase : Bool}
    {r r' t : List Account × List ByteArray} {tX : TXBToken} (hsim : Sim p r t)
    (h : insertTX crypto height (fun _ => true) countMax isCoinbase r tX = .ok r') :
    ∃ t', insertTX crypto height p none isCoinbase t tX = .ok t' ∧ Sim p r' t' ∧ Frame p t.1 t'.1 := by
  obtain ⟨hl, midr, hfr, hskip, hspend⟩ := insertTX_parts h
  obtain ⟨midt, hft, hsm, hfm⟩ := credits_sim tX.tXOutputs hsim hfr
  cases hcb : isCoinbase with
  | true =>
    have e := hskip (by simp [hcb])
    subst e
    exact ⟨midt, insertTX_of_skip hl hft (by simp []), hsm, hfm⟩
  | false =>
    obtain ⟨acc, a', hla, hsp, e⟩ := hspend (by simp [hcb])
    subst e
    have hid : a'.iD = crypto.hash160 tX.keyPublic := by
      obtain ⟨_, _, rfl⟩ := spendTX_spec hsp
      simpa using loadAccount_iD hla
    by_cases hp : p (getIndexSegment (crypto.hash160 tX.keyPublic)) = true
    · have hlt : loadAccount midt.1 (crypto.hash160 tX.keyPublic) height = some acc := by
        rw [loadAccount_seg_eq height (hsm.2.2.1 _ hp).symm]; exact hla
      refine ⟨writeAccount a' height midt, insertTX_of_spend hl hft (by simp [hp]) hlt hsp, ?_⟩
      have w := sim_write_both (account := a') (height := height) hsm (by rw [hid]; exact hp)
      exact ⟨w.1, frame_trans hfm w.2⟩
    · simp only [Bool.not_eq_true] at hp
      exact ⟨midt, insertTX_of_skip hl hft (by simp [hp]), sim_write_replay hsm (by rw [hid]; exact hp), hfm⟩

theorem rest_sim {crypto : Crypto} {p : Nat → Bool} {height : Nat} {countMax : Option Nat} :
    ∀ (tXs : List TXBToken) {r r' t : List Account × List ByteArray}, Sim p r t →
      tXs.foldlM (insertTX crypto height (fun _ => true) countMax false) r = .ok r' →
      ∃ t', tXs.foldlM (insertTX crypto height p none false) t = .ok t' ∧ Sim p r' t' ∧ Frame p t.1 t'.1
  | [], r, r', t, hsim, h => by
    simp [List.foldlM, pure, Except.pure] at h
    subst h
    exact ⟨t, rfl, hsim, frame_refl _ _⟩
  | tX :: tXs, r, r', t, hsim, h => by
    simp only [List.foldlM_cons] at h
    obtain ⟨mid, hmid, hrest⟩ := bind_eq_ok.mp h
    obtain ⟨t1, ht1, hs1, hf1⟩ := insertTX_sim hsim hmid
    obtain ⟨t2, ht2, hs2, hf2⟩ := rest_sim tXs hs1 hrest
    refine ⟨t2, ?_, hs2, frame_trans hf1 hf2⟩
    simp only [List.foldlM_cons, ht1, bind, Except.bind]
    exact ht2

theorem any_bytesEqual_iff (written : List ByteArray) (iD : ByteArray) :
    written.any (bytesEqual · iD) = true ↔ iD ∈ written := by
  simp only [List.any_eq_true, bytesEqual_iff]
  constructor
  · rintro ⟨x, hx, rfl⟩; exact hx
  · intro h; exact ⟨iD, h, rfl⟩

theorem mem_seg {accounts : List Account} {j : Nat} {a : Account} (h : a ∈ seg accounts j) :
    a ∈ accounts ∧ getIndexSegment a.iD = j := by
  simp only [seg, getAccountsSegment, List.mem_filter, beq_iff_eq] at h
  exact h

theorem finish_sim {p : Nat → Bool} {r t : List Account × List ByteArray} (height : Nat) (hsim : Sim p r t) :
    Sorted (finishBlock t.1 t.2 height) ∧
      (∀ j, p j = true → seg (finishBlock r.1 r.2 height) j = seg (finishBlock t.1 t.2 height) j) ∧
      Frame p t.1 (finishBlock t.1 t.2 height) := by
  obtain ⟨hr, ht, hseg, hmem, hall⟩ := hsim
  refine ⟨sorted_filter _ ht, ?_, ?_⟩
  · intro j hj
    simp only [finishBlock]
    rw [seg_filter, seg_filter, hseg j hj]
    apply List.filter_congr
    intro a ha
    obtain ⟨_, hidx⟩ := mem_seg ha
    have e : t.2.any (bytesEqual · a.iD) = r.2.any (bytesEqual · a.iD) := by
      apply Bool.eq_iff_iff.mpr
      rw [any_bytesEqual_iff, any_bytesEqual_iff]
      exact hmem a.iD (by rw [hidx]; exact hj)
    rw [e]
  · intro j hj
    simp only [finishBlock]
    rw [seg_filter]
    apply List.filter_eq_self.mpr
    intro a ha
    obtain ⟨_, hidx⟩ := mem_seg ha
    have hn : t.2.any (bytesEqual · a.iD) = false := by
      cases hc : t.2.any (bytesEqual · a.iD)
      · rfl
      · have := hall a.iD ((any_bytesEqual_iff _ _).mp hc)
        rw [hidx, hj] at this; simp at this
    simp [hn]

theorem sweep_sim {p : Nat → Bool} {S T : List Account} (_hS : Sorted S) (hT : Sorted T)
    (hseg : ∀ j, p j = true → seg S j = seg T j) (indexSegment height : Nat) :
    Sorted (if p indexSegment = true then (sweep T indexSegment height).1 else T) ∧
      (∀ j, p j = true → seg (sweep S indexSegment height).1 j =
        seg (if p indexSegment = true then (sweep T indexSegment height).1 else T) j) ∧
      Frame p T (if p indexSegment = true then (sweep T indexSegment height).1 else T) := by
  have keep : ∀ (L : List Account) (j : Nat), j ≠ indexSegment →
      seg (sweep L indexSegment height).1 j = seg L j := by
    intro L j hj
    simp only [sweep]
    rw [seg_filter]
    apply List.filter_eq_self.mpr
    intro a ha
    obtain ⟨_, hidx⟩ := mem_seg ha
    simp [hidx, hj]
  by_cases hpi : p indexSegment = true
  · simp only [hpi, ite_true]
    refine ⟨sorted_filter _ hT, ?_, ?_⟩
    · intro j hj
      simp only [sweep]
      rw [seg_filter, seg_filter, hseg j hj]
    · intro j hj
      have : j ≠ indexSegment := fun e => by rw [e, hpi] at hj; simp at hj
      exact keep T j this
  · simp only [Bool.not_eq_true] at hpi
    simp only [hpi, Bool.false_eq_true, ite_false]
    refine ⟨hT, ?_, frame_refl _ _⟩
    intro j hj
    have : j ≠ indexSegment := fun e => by rw [e, hpi] at hj; simp at hj
    rw [keep S j this, hseg j hj]

theorem txPart_sim {crypto : Crypto} {p : Nat → Bool} {height : Nat} {countMax : Option Nat}
    {Ssw Tsw : List Account} {rentS rentT : Int} {tXs : List TXBToken} {rS : List Account × Int}
    (hsim : Sim p (Ssw, []) (Tsw, []))
    (h : (match tXs with
      | [] => (do
          let state ← pure (Ssw, ([] : List ByteArray))
          pure (finishBlock state.1 state.2 height, rentS) : Except String (List Account × Int))
      | coinbase :: tXs => do
        let state ← insertTX crypto height (fun _ => true) countMax true (Ssw, []) coinbase
        let state ← tXs.foldlM (insertTX crypto height (fun _ => true) countMax false) state
        pure (finishBlock state.1 state.2 height, rentS)) = .ok rS) :
    ∃ rT, (match tXs with
      | [] => (do
          let state ← pure (Tsw, ([] : List ByteArray))
          pure (finishBlock state.1 state.2 height, rentT) : Except String (List Account × Int))
      | coinbase :: tXs => do
        let state ← insertTX crypto height p none true (Tsw, []) coinbase
        let state ← tXs.foldlM (insertTX crypto height p none false) state
        pure (finishBlock state.1 state.2 height, rentT)) = .ok rT ∧ Sorted rT.1 ∧
      (∀ j, p j = true → seg rS.1 j = seg rT.1 j) ∧ Frame p Tsw rT.1 := by
  cases tXs with
  | nil =>
    simp [pure, Except.pure, bind, Except.bind] at h ⊢
    subst h
    obtain ⟨hsf, hsegf, hff⟩ := finish_sim height hsim
    exact ⟨hsf, hsegf, hff⟩
  | cons coinbase rest =>
    simp only at h ⊢
    obtain ⟨st1, h1, hrest⟩ := bind_eq_ok.mp h
    obtain ⟨st2, h2, hfin⟩ := bind_eq_ok.mp hrest
    simp [pure, Except.pure] at hfin
    subst hfin
    obtain ⟨t1, ht1, hs1, hf1⟩ := insertTX_sim hsim h1
    obtain ⟨t2, ht2, hs2, hf2⟩ := rest_sim rest hs1 h2
    obtain ⟨hsf, hsegf, hff⟩ := finish_sim height hs2
    refine ⟨(finishBlock t2.1 t2.2 height, rentT), ?_, hsf, hsegf, frame_trans (frame_trans hf1 hf2) hff⟩
    simp [ht1, ht2, bind, Except.bind, pure, Except.pure]

theorem insertTXs_sim {crypto : Crypto} {p : Nat → Bool} {S T : List Account} {block : Block}
    {rS : List Account × Int} (hS : Sorted S) (hT : Sorted T) (hseg : ∀ j, p j = true → seg S j = seg T j)
    (h : insertTXs crypto S block (fun _ => true) true = .ok rS) :
    ∃ rT, insertTXs crypto T block p false = .ok rT ∧ Sorted rT.1 ∧
      (∀ j, p j = true → seg rS.1 j = seg rT.1 j) ∧ Frame p T rT.1 := by
  have hseg0 := sweep_sim hS hT hseg (block.header.height % COUNT_SEGMENTS) block.header.height
  have hSs : Sorted (sweep S (block.header.height % COUNT_SEGMENTS) block.header.height).1 := sorted_filter _ hS
  unfold insertTXs at h ⊢
  simp only [ite_true] at h
  generalize hsw : sweep S (block.header.height % COUNT_SEGMENTS) block.header.height = sw at h hSs hseg0
  obtain ⟨Ssw, rentS⟩ := sw
  simp only at h hSs hseg0
  simp only [Bool.false_eq_true, ite_false]
  by_cases hpi : p (block.header.height % COUNT_SEGMENTS) = true
  · simp only [hpi, ite_true] at hseg0 ⊢
    generalize hswT : sweep T (block.header.height % COUNT_SEGMENTS) block.header.height = swT at hseg0 ⊢
    obtain ⟨Tsw, rentT⟩ := swT
    simp only at hseg0 ⊢
    obtain ⟨hTs, hsegs, hframe⟩ := hseg0
    obtain ⟨rT, hrT, hsr, hsegr, hfr⟩ := txPart_sim (rentT := rentT) ⟨hSs, hTs, hsegs, by simp, by simp⟩ h
    exact ⟨rT, hrT, hsr, hsegr, frame_trans hframe hfr⟩
  · simp only [Bool.not_eq_true] at hpi
    simp only [hpi, Bool.false_eq_true, ite_false] at hseg0 ⊢
    obtain ⟨hTs, hsegs, hframe⟩ := hseg0
    obtain ⟨rT, hrT, hsr, hsegr, hfr⟩ := txPart_sim (rentT := 0) ⟨hSs, hTs, hsegs, by simp, by simp⟩ h
    exact ⟨rT, hrT, hsr, hsegr, frame_trans hframe hfr⟩

theorem acceptChainFrom_append {crypto : Crypto} {iDToken : ByteArray} :
    ∀ (l1 l2 : List Block) (height : Nat) (accounts : List Account),
      acceptChainFrom crypto iDToken height accounts (l1 ++ l2) =
        acceptChainFrom crypto iDToken height accounts l1 >>= fun s =>
          acceptChainFrom crypto iDToken (height + l1.length) s l2
  | [], l2, height, accounts => by simp [acceptChainFrom]
  | b :: l1, l2, height, accounts => by
    simp only [List.cons_append, acceptChainFrom, List.length_cons]
    by_cases hh : b.header.height ≠ height + 1
    · rw [ite_eq_left hh, ite_eq_left hh]; rfl
    · simp only [ne_eq, Decidable.not_not] at hh
      simp only [hh, ne_eq, not_true_eq_false, ite_false, bind_assoc]
      congr 1
      funext s
      rw [acceptChainFrom_append l1 l2 (height + 1) s]
      congr 2
      funext s'
      congr 1
      omega

def blockDefault : Block where
  header :=
    { version := 0, hashPrevious := ByteArray.empty, merkleRoot := ByteArray.empty, hashAccounts := ByteArray.empty,
      hashAnchors := ByteArray.empty, nonce := 0, height := 0 }
  tXs := []

def stateAt (crypto : Crypto) (iDToken : ByteArray) (blocks : List Block) (height : Nat) : List Account :=
  match acceptChain crypto iDToken (blocks.take height) with
  | .ok accounts => accounts
  | .error _ => []

def blockAt (blocks : List Block) (index : Nat) : Block :=
  blocks.getD index blockDefault

theorem chain_prefix {crypto : Crypto} {iDToken : ByteArray} {blocks : List Block} {accounts : List Account}
    (h : acceptChain crypto iDToken blocks = .ok accounts) (m : Nat) :
    acceptChain crypto iDToken (blocks.take m) = .ok (stateAt crypto iDToken blocks m) := by
  have e : blocks = blocks.take m ++ blocks.drop m := (List.take_append_drop m blocks).symm
  rw [acceptChain, e, acceptChainFrom_append] at h
  obtain ⟨s, hs, _⟩ := bind_eq_ok.mp h
  simp only [stateAt, acceptChain] at hs ⊢
  rw [hs]

theorem chain_step {crypto : Crypto} {iDToken : ByteArray} {blocks : List Block} {accounts : List Account}
    (h : acceptChain crypto iDToken blocks = .ok accounts) (m : Nat) (hm : m < blocks.length) :
    (blockAt blocks m).header.height = m + 1 ∧
      acceptBlock crypto iDToken (stateAt crypto iDToken blocks m) (blockAt blocks m) =
        .ok (stateAt crypto iDToken blocks (m + 1)) := by
  have h1 := chain_prefix h (m + 1)
  have hb : blocks.take (m + 1) = blocks.take m ++ [blockAt blocks m] := by
    rw [List.take_add_one]
    simp [blockAt, List.getD, List.getElem?_eq_getElem hm]
  rw [acceptChain, hb, acceptChainFrom_append] at h1
  rw [← acceptChain, chain_prefix h m] at h1
  simp only [List.length_take, Nat.min_eq_left (by omega : m ≤ blocks.length), Nat.zero_add] at h1
  change acceptChainFrom crypto iDToken m (stateAt crypto iDToken blocks m) [blockAt blocks m] = _ at h1
  unfold acceptChainFrom at h1
  by_cases hh : (blockAt blocks m).header.height ≠ m + 1
  · simp [hh, bind, Except.bind] at h1
  · simp only [ne_eq, Decidable.not_not] at hh
    simp only [hh, ne_eq, not_true_eq_false, ite_false] at h1
    obtain ⟨s, hs, hrest⟩ := bind_eq_ok.mp h1
    simp [acceptChainFrom, pure, Except.pure] at hrest
    exact ⟨hh, by rw [hs, hrest]⟩

theorem chain_sorted {crypto : Crypto} {iDToken : ByteArray} {blocks : List Block} {accounts : List Account}
    (h : acceptChain crypto iDToken blocks = .ok accounts) :
    ∀ m, m ≤ blocks.length → Sorted (stateAt crypto iDToken blocks m)
  | 0, _ => by simp [stateAt, acceptChain, acceptChainFrom, pure, Except.pure, Sorted]
  | m + 1, hm => by
    obtain ⟨hh, hacc⟩ := chain_step h m (by omega)
    exact (acceptBlock_supply (chain_sorted h m (by omega)) hh hacc).1

def sweepHeight (height indexSegment : Nat) : Nat :=
  height - (height - indexSegment) % COUNT_SEGMENTS

def windowSweeps (crypto : Crypto) (iDToken : ByteArray) (blocks : List Block) (height : Nat) :
    List (ByteArray × Block) :=
  (List.range COUNT_SEGMENTS).map fun (i : Nat) =>
    (serializeAccounts (seg (stateAt crypto iDToken blocks (sweepHeight height i)) i),
      blockAt blocks (sweepHeight height i - 1))

def WireFits (crypto : Crypto) (iDToken : ByteArray) (blocks : List Block) : Prop :=
  ∀ m, m ≤ blocks.length → (stateAt crypto iDToken blocks m).length ≤ 2147483647 ∧
    ∀ a ∈ stateAt crypto iDToken blocks m, Fits a

theorem count_segments : COUNT_SEGMENTS = 2048 := by decide

theorem sweepHeight_spec {height i : Nat} (hH : COUNT_SEGMENTS ≤ height) (hi : i < COUNT_SEGMENTS) :
    height + 1 - COUNT_SEGMENTS ≤ sweepHeight height i ∧ sweepHeight height i ≤ height ∧
      sweepHeight height i % COUNT_SEGMENTS = i := by
  simp only [sweepHeight, count_segments] at *
  omega

theorem acceptBlock_hash {crypto : Crypto} {iDToken : ByteArray} {accounts accounts' : List Account} {block : Block}
    (h : acceptBlock crypto iDToken accounts block = .ok accounts') :
    bytesEqual (crypto.sha256 (serializeAccounts (seg accounts' (block.header.height % COUNT_SEGMENTS))))
      block.header.hashAccounts = true := by
  unfold acceptBlock at h
  obtain ⟨_, _, hins⟩ := bind_eq_ok.mp h
  unfold insertBlock at hins
  obtain ⟨result, _, hrest⟩ := bind_eq_ok.mp hins
  obtain ⟨rows, rent⟩ := result
  simp only at hrest
  obtain ⟨_, _, hrest⟩ := bind_eq_ok.mp hrest
  obtain ⟨_, hhash, hfin⟩ := bind_eq_ok.mp hrest
  simp [pure, Except.pure] at hfin
  subst hfin
  unfold verifyHashAccounts at hhash
  by_cases hb : bytesEqual (crypto.sha256 (serializeAccounts (getAccountsSegment rows (block.header.height % COUNT_SEGMENTS))))
      block.header.hashAccounts = true
  · exact hb
  · simp [hb] at hhash

theorem mapM_ok {α β ε : Type} (f : α → Except ε β) (g : α → β) :
    ∀ (l : List α), (∀ x ∈ l, f x = .ok (g x)) → l.mapM f = .ok (l.map g)
  | [], _ => rfl
  | x :: l, h => by
    rw [List.mapM_cons, h x List.mem_cons_self, mapM_ok f g l (fun y hy => h y (List.mem_cons_of_mem _ hy))]
    rfl

theorem window_segment {crypto : Crypto} {iDToken : ByteArray} {blocks : List Block} {accounts : List Account}
    {height i : Nat} (h : acceptChain crypto iDToken blocks = .ok accounts) (hH : COUNT_SEGMENTS ≤ height)
    (hlen : height ≤ blocks.length) (hfit : WireFits crypto iDToken blocks) (hi : i < COUNT_SEGMENTS) :
    (blockAt blocks (sweepHeight height i - 1)).header.height = sweepHeight height i ∧
      bytesEqual (crypto.sha256 (serializeAccounts (seg (stateAt crypto iDToken blocks (sweepHeight height i)) i)))
        (blockAt blocks (sweepHeight height i - 1)).header.hashAccounts = true ∧
      parseSegment (serializeAccounts (seg (stateAt crypto iDToken blocks (sweepHeight height i)) i))
        ((blockAt blocks (sweepHeight height i - 1)).header.height % COUNT_SEGMENTS) =
          some (seg (stateAt crypto iDToken blocks (sweepHeight height i)) i) := by
  obtain ⟨h1, h2, h3⟩ := sweepHeight_spec hH hi
  have hc : COUNT_SEGMENTS = 2048 := count_segments
  have hpos : 1 ≤ sweepHeight height i := by omega
  obtain ⟨hbh, hacc⟩ := chain_step h (sweepHeight height i - 1) (by omega)
  rw [show sweepHeight height i - 1 + 1 = sweepHeight height i by omega] at hbh hacc
  have hhash := acceptBlock_hash hacc
  rw [hbh, h3] at hhash
  refine ⟨hbh, hhash, ?_⟩
  rw [hbh, h3]
  have hs := chain_sorted h (sweepHeight height i) (by omega)
  obtain ⟨hl, hf⟩ := hfit (sweepHeight height i) (by omega)
  apply parseSegment_serialize _ _ (sorted_seg hs i)
  · intro a ha; exact hf a (mem_seg ha).1
  · intro a ha; exact (mem_seg ha).2
  · have := List.length_filter_le (fun (a : Account) => getIndexSegment a.iD == i) (stateAt crypto iDToken blocks (sweepHeight height i))
    simp only [seg, getAccountsSegment]
    omega

theorem acceptBlock_insertTXs {crypto : Crypto} {iDToken : ByteArray} {accounts accounts' : List Account}
    {block : Block} (h : acceptBlock crypto iDToken accounts block = .ok accounts') :
    ∃ rent, insertTXs crypto accounts block (fun _ => true) true = .ok (accounts', rent) := by
  unfold acceptBlock at h
  obtain ⟨_, _, hins⟩ := bind_eq_ok.mp h
  unfold insertBlock at hins
  obtain ⟨result, hres, hrest⟩ := bind_eq_ok.mp hins
  obtain ⟨rows, rent⟩ := result
  simp only at hrest
  obtain ⟨_, _, hrest⟩ := bind_eq_ok.mp hrest
  obtain ⟨_, _, hfin⟩ := bind_eq_ok.mp hrest
  simp [pure, Except.pure] at hfin
  subst hfin
  exact ⟨rent, hres⟩

theorem flatten_range_single {α : Type} (f : Nat → List α) (j : Nat) (hf : ∀ i, i ≠ j → f i = []) :
    ∀ n, j < n → ((List.range n).map f).flatten = f j
  | 0, h => absurd h (Nat.not_lt_zero _)
  | n + 1, h => by
    rw [List.range_succ, List.map_append, List.flatten_append]
    by_cases hj : j < n
    · rw [flatten_range_single f j hf n hj]
      simp [hf n (by omega)]
    · have e : j = n := by omega
      subst e
      have : ((List.range j).map f).flatten = [] := by
        simp only [List.flatten_eq_nil_iff, List.mem_map, List.mem_range]
        rintro l ⟨i, hi, rfl⟩
        exact hf i (by omega)
      simp [this]

theorem seg_seg (accounts : List Account) (i j : Nat) :
    seg (seg accounts i) j = if i = j then seg accounts i else [] := by
  simp only [seg, getAccountsSegment, List.filter_filter]
  by_cases h : i = j
  · subst h; simp
  · simp only [h, ite_false, List.filter_eq_nil_iff, Bool.and_eq_true, beq_iff_eq, not_and]
    intro a _ hj hi; exact h (hi.symm.trans hj)

theorem seg_empty_of_large (accounts : List Account) {j : Nat} (hj : COUNT_SEGMENTS ≤ j) : seg accounts j = [] := by
  simp only [seg, getAccountsSegment, List.filter_eq_nil_iff, beq_iff_eq]
  intro a _ e
  have := getIndexSegment_lt a.iD
  omega

theorem window_blocks {crypto : Crypto} {iDToken : ByteArray} {blocks : List Block} {accounts : List Account}
    {height : Nat} (h : acceptChain crypto iDToken blocks = .ok accounts) (hH : COUNT_SEGMENTS ≤ height)
    (hlen : height ≤ blocks.length) :
    ((List.range COUNT_SEGMENTS).map fun (i : Nat) => blockAt blocks (sweepHeight height i - 1)).mergeSort
        (fun (block1 block2 : Block) => decide (block1.header.height ≤ block2.header.height)) =
      (List.range' (height - COUNT_SEGMENTS) COUNT_SEGMENTS).map (blockAt blocks) := by
  have hc : COUNT_SEGMENTS = 2048 := count_segments
  have hheight : ∀ m, m < blocks.length → (blockAt blocks m).header.height = m + 1 :=
    fun m hm => (chain_step h m hm).1
  have hI1 : List.Perm ((List.range COUNT_SEGMENTS).map fun (i : Nat) => sweepHeight height i - 1)
      (List.range' (height - COUNT_SEGMENTS) COUNT_SEGMENTS) := by
    apply (List.perm_ext_iff_of_nodup _ List.nodup_range').mpr
    · intro m
      simp only [List.mem_map, List.mem_range, List.mem_range'_1]
      constructor
      · rintro ⟨i, hi, rfl⟩
        obtain ⟨a1, a2, _⟩ := sweepHeight_spec hH hi
        omega
      · intro hm
        refine ⟨(m + 1) % COUNT_SEGMENTS, Nat.mod_lt _ (by omega), ?_⟩
        simp only [sweepHeight, hc] at *
        omega
    · rw [List.Nodup, List.pairwise_map]
      apply List.Pairwise.imp_of_mem _ List.nodup_range
      intro x y hx hy hne e
      simp only [List.mem_range] at hx hy
      obtain ⟨x1, x2, x3⟩ := sweepHeight_spec hH hx
      obtain ⟨y1, y2, y3⟩ := sweepHeight_spec hH hy
      have : sweepHeight height x = sweepHeight height y := by omega
      exact hne (by rw [← x3, ← y3, this])
  have hperm : List.Perm ((List.range COUNT_SEGMENTS).map fun (i : Nat) => blockAt blocks (sweepHeight height i - 1))
      ((List.range' (height - COUNT_SEGMENTS) COUNT_SEGMENTS).map (blockAt blocks)) := by
    have := hI1.map (blockAt blocks)
    rw [List.map_map] at this
    exact this
  have hmem : ∀ b ∈ (List.range' (height - COUNT_SEGMENTS) COUNT_SEGMENTS).map (blockAt blocks),
      ∃ m, m < blocks.length ∧ b = blockAt blocks m := by
    intro b hb
    simp only [List.mem_map, List.mem_range'_1] at hb
    obtain ⟨m, hm, rfl⟩ := hb
    exact ⟨m, by omega, rfl⟩
  have hsorted := List.pairwise_mergeSort (le := fun (b1 b2 : Block) => decide (b1.header.height ≤ b2.header.height))
    (by intro a b c hab hbc; simp only [decide_eq_true_eq] at *; omega)
    (by intro a b; simp only [Bool.or_eq_true, decide_eq_true_eq]; omega)
    ((List.range COUNT_SEGMENTS).map fun (i : Nat) => blockAt blocks (sweepHeight height i - 1))
  apply List.Perm.eq_of_pairwise _ hsorted _ ((List.mergeSort_perm _ _).trans hperm)
  · intro a b ha hb hab hba
    obtain ⟨ma, hma, rfl⟩ := hmem a ((List.mergeSort_perm _ _).trans hperm |>.subset ha)
    obtain ⟨mb, hmb, rfl⟩ := hmem b hb
    simp only [decide_eq_true_eq] at hab hba
    rw [hheight ma hma, hheight mb hmb] at hab hba
    rw [show ma = mb by omega]
  · rw [List.pairwise_map]
    apply (List.pairwise_lt_range' (s := height - COUNT_SEGMENTS) (n := COUNT_SEGMENTS)).imp_of_mem
    intro x y hx hy hxy
    simp only [List.mem_range'_1] at hx hy
    simp only [decide_eq_true_eq]
    rw [hheight x (by omega), hheight y (by omega)]
    omega

theorem mapM_map {α β γ ε : Type} (f : β → Except ε γ) (w : α → β) :
    ∀ (l : List α), (l.map w).mapM f = l.mapM (f ∘ w)
  | [] => rfl
  | x :: l => by simp only [List.map_cons, List.mapM_cons, mapM_map f w l, Function.comp]

theorem carried_fold {crypto : Crypto} {iDToken : ByteArray} {blocks : List Block} {accounts : List Account}
    {height : Nat} (h : acceptChain crypto iDToken blocks = .ok accounts) (hlen : height ≤ blocks.length)
    (applied : Block → Nat → Bool)
    (happlied : ∀ m, m < blocks.length → ∀ j,
      applied (blockAt blocks m) j = true ↔ j < COUNT_SEGMENTS ∧ sweepHeight height j ≤ m) :
    ∀ (n m : Nat) (T : List Account), m + n ≤ height → Sorted T →
      (∀ j, j < COUNT_SEGMENTS → seg T j = seg (stateAt crypto iDToken blocks (max m (sweepHeight height j))) j) →
      ∃ T', ((List.range' m n).map (blockAt blocks)).foldlM
          (fun (accounts : List Account) (blockCarried : Block) => do
            let __x ← insertTXs crypto accounts blockCarried (applied blockCarried) false
            pure __x.fst) T = .ok T' ∧ Sorted T' ∧
        ∀ j, j < COUNT_SEGMENTS →
          seg T' j = seg (stateAt crypto iDToken blocks (max (m + n) (sweepHeight height j))) j
  | 0, m, T, _, hs, hinv => ⟨T, rfl, hs, by simpa using hinv⟩
  | n + 1, m, T, hmn, hs, hinv => by
    have hm : m < blocks.length := by omega
    obtain ⟨_, hacc⟩ := chain_step h m hm
    obtain ⟨rent, hins⟩ := acceptBlock_insertTXs hacc
    have hSm := chain_sorted h m (by omega)
    have hpre : ∀ j, applied (blockAt blocks m) j = true →
        seg (stateAt crypto iDToken blocks m) j = seg T j := by
      intro j hj
      obtain ⟨hj1, hj2⟩ := (happlied m hm j).mp hj
      rw [hinv j hj1, Nat.max_eq_left hj2]
    obtain ⟨rT, hrT, hsr, hsegr, hfr⟩ := insertTXs_sim hSm hs hpre hins
    have hinv1 : ∀ j, j < COUNT_SEGMENTS →
        seg rT.1 j = seg (stateAt crypto iDToken blocks (max (m + 1) (sweepHeight height j))) j := by
      intro j hj
      by_cases hle : sweepHeight height j ≤ m
      · rw [Nat.max_eq_left (by omega), ← hsegr j ((happlied m hm j).mpr ⟨hj, hle⟩)]
      · have hpf : applied (blockAt blocks m) j = false := by
          cases hc : applied (blockAt blocks m) j
          · rfl
          · exact absurd ((happlied m hm j).mp hc).2 hle
        rw [hfr j hpf, hinv j hj, Nat.max_eq_right (by omega), Nat.max_eq_right (by omega)]
    obtain ⟨T', hT', hs', hinv'⟩ := carried_fold h hlen applied happlied n (m + 1) rT.1 (by omega) hsr hinv1
    refine ⟨T', ?_, hs', ?_⟩
    · rw [List.range'_succ, List.map_cons, List.foldlM_cons]
      simp only [hrT, bind, Except.bind, pure, Except.pure]
      exact hT'
    · intro j hj
      rw [hinv' j hj]
      congr 2
      omega

theorem ok_bind {ε α β : Type} (a : α) (f : α → Except ε β) : (Except.ok a >>= f) = f a := rfl

theorem install_eq_replay {crypto : Crypto} {iDToken : ByteArray} {blocks : List Block} {accounts : List Account}
    {height : Nat} (h : acceptChain crypto iDToken blocks = .ok accounts) (hH : COUNT_SEGMENTS ≤ height)
    (hlen : height ≤ blocks.length) (hfit : WireFits crypto iDToken blocks) :
    install crypto (windowSweeps crypto iDToken blocks height) = .ok (stateAt crypto iDToken blocks height) := by
  have hc : COUNT_SEGMENTS = 2048 := count_segments
  unfold install windowSweeps
  rw [mapM_map, mapM_ok _ (fun (i : Nat) => seg (stateAt crypto iDToken blocks (sweepHeight height i)) i) _ ?hall]
  case hall =>
    intro i hi
    obtain ⟨_, hhash, hparse⟩ := window_segment h hH hlen hfit (List.mem_range.mp hi)
    simp [Function.comp, hhash, hparse, pure, Except.pure]
  rw [ok_bind]
  dsimp only
  have hb : List.map Prod.snd (List.map (fun (i : Nat) =>
      (serializeAccounts (seg (stateAt crypto iDToken blocks (sweepHeight height i)) i),
        blockAt blocks (sweepHeight height i - 1))) (List.range COUNT_SEGMENTS)) =
      (List.range COUNT_SEGMENTS).map fun (i : Nat) => blockAt blocks (sweepHeight height i - 1) := by
    simp [List.map_map, Function.comp]
  rw [hb, window_blocks h hH hlen]
  have hdrop : List.drop 1 ((List.range' (height - COUNT_SEGMENTS) COUNT_SEGMENTS).map (blockAt blocks)) =
      (List.range' (height - COUNT_SEGMENTS + 1) 2047).map (blockAt blocks) := by
    rw [hc, show (2048 : Nat) = 2047 + 1 from rfl, List.range'_succ]
    simp
  rw [hdrop]
  let appliedF : Block → Nat → Bool := fun (blockCarried : Block) =>
    isSegmentAppliedInstall (List.map (fun (i : Nat) =>
        (serializeAccounts (seg (stateAt crypto iDToken blocks (sweepHeight height i)) i),
          blockAt blocks (sweepHeight height i - 1))) (List.range COUNT_SEGMENTS)) blockCarried.header.height
  have happlied : ∀ m, m < blocks.length → ∀ j,
      appliedF (blockAt blocks m) j = true ↔ j < COUNT_SEGMENTS ∧ sweepHeight height j ≤ m := by
    intro m hm j
    simp only [appliedF, isSegmentAppliedInstall]
    by_cases hj : j < COUNT_SEGMENTS
    · obtain ⟨a1, a2, _⟩ := sweepHeight_spec hH hj
      have hb1 := (chain_step h m hm).1
      have hb2 := (chain_step h (sweepHeight height j - 1) (by omega)).1
      rw [show sweepHeight height j - 1 + 1 = sweepHeight height j by omega] at hb2
      simp [hj, hb1, hb2]
      omega
    · simp [hj]
  have hsorted0 : Sorted ((List.range COUNT_SEGMENTS).map fun (i : Nat) =>
      seg (stateAt crypto iDToken blocks (sweepHeight height i)) i).flatten := by
    simp only [Sorted, List.pairwise_flatten, List.mem_map, List.mem_range]
    constructor
    · rintro l ⟨i, hi, rfl⟩
      exact sorted_seg (chain_sorted h _ (by have := (sweepHeight_spec hH hi).2.1; omega)) i
    · rw [List.pairwise_map]
      apply List.Pairwise.imp_of_mem _ List.pairwise_lt_range
      intro i k hi hk hik x hx y hy
      simp only [List.mem_range] at hi hk
      obtain ⟨hxm, hxi⟩ := mem_seg hx
      obtain ⟨hym, hyk⟩ := mem_seg hy
      have fx := ((hfit _ (by have := (sweepHeight_spec hH hi).2.1; omega)).2 x hxm).1
      have fy := ((hfit _ (by have := (sweepHeight_spec hH hk).2.1; omega)).2 y hym).1
      exact isLessThan_of_index fx fy (by rw [hxi, hyk]; exact hik)
  have hinv0 : ∀ j, j < COUNT_SEGMENTS →
      seg ((List.range COUNT_SEGMENTS).map fun (i : Nat) =>
        seg (stateAt crypto iDToken blocks (sweepHeight height i)) i).flatten j =
      seg (stateAt crypto iDToken blocks (max (height - COUNT_SEGMENTS + 1) (sweepHeight height j))) j := by
    intro j hj
    have e1 : seg ((List.range COUNT_SEGMENTS).map fun (i : Nat) =>
        seg (stateAt crypto iDToken blocks (sweepHeight height i)) i).flatten j =
        ((List.range COUNT_SEGMENTS).map fun (i : Nat) =>
          seg (seg (stateAt crypto iDToken blocks (sweepHeight height i)) i) j).flatten := by
      simp only [seg, getAccountsSegment, List.filter_flatten, List.map_map]
      rfl
    rw [e1, flatten_range_single _ j (fun i hi => by rw [seg_seg]; simp [hi]) COUNT_SEGMENTS hj, seg_seg]
    simp only [ite_true]
    rw [Nat.max_eq_right (by have := (sweepHeight_spec hH hj).1; omega)]
  have hmn : height - COUNT_SEGMENTS + 1 + 2047 ≤ height := by omega
  obtain ⟨T', hT', hs', hinv'⟩ := carried_fold h hlen appliedF happlied 2047 (height - COUNT_SEGMENTS + 1)
    ((List.range COUNT_SEGMENTS).map fun (i : Nat) =>
      seg (stateAt crypto iDToken blocks (sweepHeight height i)) i).flatten hmn hsorted0 hinv0
  have heq : T' = stateAt crypto iDToken blocks height := by
    apply eq_of_seg_eq hs' (chain_sorted h height hlen)
    intro j
    by_cases hj : j < COUNT_SEGMENTS
    · rw [hinv' j hj, show height - COUNT_SEGMENTS + 1 + 2047 = height by omega,
        Nat.max_eq_left (sweepHeight_spec hH hj).2.1]
    · rw [seg_empty_of_large _ (by omega), seg_empty_of_large _ (by omega)]
  rw [← heq]
  generalize hL : List.map (blockAt blocks) (List.range' (height - COUNT_SEGMENTS + 1) 2047) = L at hT' ⊢
  generalize hT0 : ((List.range COUNT_SEGMENTS).map fun (i : Nat) =>
      seg (stateAt crypto iDToken blocks (sweepHeight height i)) i).flatten = T0 at hT' ⊢
  exact hT'

end BTokenModel
