import BTokenModel.DatabaseAccounts

namespace BTokenModel

theorem bind_eq_ok {ε α β : Type} {x : Except ε α} {f : α → Except ε β} {r : β} :
    (x >>= f) = Except.ok r ↔ ∃ y, x = Except.ok y ∧ f y = Except.ok r := by
  cases x <;> simp [bind, Except.bind]

theorem isLessThanList_irrefl : ∀ (l : List UInt8), isLessThan.isLessThanList l l = false
  | [] => rfl
  | b :: l => by simp [isLessThan.isLessThanList, isLessThanList_irrefl l]

theorem isLessThanList_trans : ∀ (l1 l2 l3 : List UInt8),
    isLessThan.isLessThanList l1 l2 = true → isLessThan.isLessThanList l2 l3 = true →
      isLessThan.isLessThanList l1 l3 = true
  | [], [], _, h, _ => by simp [isLessThan.isLessThanList] at h
  | [], _ :: _, [], _, h => by simp [isLessThan.isLessThanList] at h
  | [], _ :: _, _ :: _, _, _ => rfl
  | _ :: _, [], _, h, _ => by simp [isLessThan.isLessThanList] at h
  | _ :: _, _ :: _, [], _, h => by simp [isLessThan.isLessThanList] at h
  | a :: l1, b :: l2, c :: l3, h1, h2 => by
    simp only [isLessThan.isLessThanList, Bool.or_eq_true, decide_eq_true_eq, Bool.and_eq_true, beq_iff_eq] at *
    rcases h1 with h1 | ⟨rfl, h1⟩ <;> rcases h2 with h2 | ⟨rfl, h2⟩
    · left; simp [UInt8.lt_iff_toNat_lt] at *; omega
    · left; exact h1
    · left; exact h2
    · right; exact ⟨rfl, isLessThanList_trans l1 l2 l3 h1 h2⟩

theorem isLessThanList_total : ∀ (l1 l2 : List UInt8),
    isLessThan.isLessThanList l1 l2 = false → l1 ≠ l2 → isLessThan.isLessThanList l2 l1 = true
  | [], [], _, h => absurd rfl h
  | [], _ :: _, h, _ => by simp [isLessThan.isLessThanList] at h
  | _ :: _, [], _, _ => rfl
  | a :: l1, b :: l2, h1, h2 => by
    simp only [isLessThan.isLessThanList, Bool.or_eq_true, decide_eq_true_eq, Bool.and_eq_true, beq_iff_eq,
      Bool.or_eq_false_iff, decide_eq_false_iff_not, Bool.and_eq_false_imp] at *
    by_cases hab : a = b
    · subst hab
      right
      refine ⟨rfl, isLessThanList_total l1 l2 ?_ ?_⟩
      · cases h : isLessThan.isLessThanList l1 l2 <;> simp_all
      · intro h; exact h2 (by rw [h])
    · left
      have := h1.1
      simp [UInt8.lt_iff_toNat_lt] at *
      have hne : a.toNat ≠ b.toNat := fun h => hab (UInt8.toNat_inj.mp h)
      omega

theorem bytesEqual_iff (a b : ByteArray) : bytesEqual a b = true ↔ a = b := by
  cases a; cases b; simp [bytesEqual]

theorem toList_inj_bytes (a b : ByteArray) : a.data.toList = b.data.toList ↔ a = b := by
  cases a; cases b; simp [Array.toList_inj]

theorem isLessThan_irrefl (a : ByteArray) : isLessThan a a = false := by
  simp [isLessThan, isLessThanList_irrefl]

theorem isLessThan_trans {a b c : ByteArray} (h1 : isLessThan a b = true) (h2 : isLessThan b c = true) :
    isLessThan a c = true := by
  simp only [isLessThan] at *
  exact isLessThanList_trans _ _ _ h1 h2

theorem isLessThan_total {a b : ByteArray} (h1 : isLessThan a b = false) (h2 : a ≠ b) :
    isLessThan b a = true := by
  simp only [isLessThan] at *
  exact isLessThanList_total _ _ h1 (fun h => h2 ((toList_inj_bytes a b).mp h))

theorem ne_of_isLessThan {a b : ByteArray} (h : isLessThan a b = true) : a ≠ b := by
  intro hab; subst hab; simp [isLessThan_irrefl] at h

def Sorted (accounts : List Account) : Prop :=
  accounts.Pairwise fun (a b : Account) => isLessThan a.iD b.iD = true

def findAccount (accounts : List Account) (iD : ByteArray) : Option Account :=
  accounts.find? fun (account : Account) => bytesEqual account.iD iD

theorem mem_upsertAccount {account x : Account} {accounts : List Account} (h : x ∈ upsertAccount account accounts) :
    x = account ∨ x ∈ accounts := by
  induction accounts with
  | nil => simp [upsertAccount] at h; exact Or.inl h
  | cons head tail ih =>
    simp only [upsertAccount] at h
    split at h
    · simp at h; rcases h with h | h | h <;> simp_all
    · split at h
      · simp at h; rcases h with h | h <;> simp_all
      · simp at h; rcases h with h | h
        · simp_all
        · rcases ih h with h | h <;> simp_all

theorem sorted_upsertAccount {account : Account} {accounts : List Account} (h : Sorted accounts) :
    Sorted (upsertAccount account accounts) := by
  induction accounts with
  | nil => simp [upsertAccount, Sorted]
  | cons head tail ih =>
    simp only [Sorted, List.pairwise_cons] at h
    simp only [upsertAccount]
    split
    · rename_i hlt
      simp only [Sorted, List.pairwise_cons, List.mem_cons]
      refine ⟨?_, h.1, h.2⟩
      intro x hx
      rcases hx with rfl | hx
      · exact hlt
      · exact isLessThan_trans hlt (h.1 x hx)
    · split
      · rename_i _ heq
        have heq := (bytesEqual_iff _ _).mp heq
        simp only [Sorted, List.pairwise_cons]
        refine ⟨?_, h.2⟩
        intro x hx
        rw [heq]; exact h.1 x hx
      · rename_i hlt hne
        have hne : account.iD ≠ head.iD := fun e => hne ((bytesEqual_iff _ _).mpr e)
        have hgt : isLessThan head.iD account.iD = true :=
          isLessThan_total (by simpa using hlt) hne
        simp only [Sorted, List.pairwise_cons]
        refine ⟨?_, ih h.2⟩
        intro x hx
        rcases mem_upsertAccount hx with rfl | hx
        · exact hgt
        · exact h.1 x hx

theorem findAccount_eq_none_of_lt {iD : ByteArray} {accounts : List Account}
    (h : ∀ x ∈ accounts, isLessThan iD x.iD = true) : findAccount accounts iD = none := by
  simp only [findAccount, List.find?_eq_none]
  intro x hx heq
  have := ne_of_isLessThan (h x hx)
  exact this ((bytesEqual_iff _ _).mp heq).symm

theorem findAccount_upsertAccount {account : Account} {accounts : List Account} (h : Sorted accounts)
    (iD : ByteArray) :
    findAccount (upsertAccount account accounts) iD =
      if bytesEqual account.iD iD then some account else findAccount accounts iD := by
  induction accounts with
  | nil => simp [findAccount, upsertAccount, List.find?]
  | cons head tail ih =>
    simp only [Sorted, List.pairwise_cons] at h
    simp only [upsertAccount]
    split
    · simp [findAccount, List.find?]
      split <;> simp_all
    · split
      · rename_i _ heq
        have heq := (bytesEqual_iff _ _).mp heq
        simp [findAccount, List.find?, heq]
        split <;> simp_all
      · rename_i hlt hne
        have ih := ih h.2
        simp only [findAccount] at ih ⊢
        simp only [List.find?]
        by_cases ha : bytesEqual account.iD iD = true
        · have hh : bytesEqual head.iD iD = false := by
            have e := (bytesEqual_iff _ _).mp ha
            cases hb : bytesEqual head.iD iD
            · rfl
            · exact absurd ((bytesEqual_iff _ _).mp hb) (by rw [e] at hne; intro x; exact hne ((bytesEqual_iff _ _).mpr (by rw [x])))
          simp [hh, ih, ha]
        · simp [ih, ha]

theorem sum_upsertAccount (f : Account → Int) {account : Account} {accounts : List Account} (h : Sorted accounts) :
    ((upsertAccount account accounts).map f).sum =
      (accounts.map f).sum - (findAccount accounts account.iD).elim 0 f + f account := by
  induction accounts with
  | nil => simp [upsertAccount, findAccount]
  | cons head tail ih =>
    simp only [Sorted, List.pairwise_cons] at h
    simp only [upsertAccount]
    split
    · rename_i hlt
      have hnone : findAccount (head :: tail) account.iD = none := by
        apply findAccount_eq_none_of_lt
        intro x hx
        rcases List.mem_cons.mp hx with rfl | hx
        · exact hlt
        · exact isLessThan_trans hlt (h.1 x hx)
      rw [hnone]
      simp; omega
    · split
      · rename_i _ heq
        have heq := (bytesEqual_iff _ _).mp heq
        have hsome : findAccount (head :: tail) account.iD = some head := by
          simp [findAccount, List.find?, heq, (bytesEqual_iff _ _).mpr rfl]
        rw [hsome]
        simp; omega
      · rename_i hlt hne
        have hfind : findAccount (head :: tail) account.iD = findAccount tail account.iD := by
          have hb : bytesEqual head.iD account.iD = false := by
            cases hb : bytesEqual head.iD account.iD
            · rfl
            · exact absurd ((bytesEqual_iff _ _).mpr ((bytesEqual_iff _ _).mp hb).symm) hne
          simp [findAccount, List.find?, hb]
        rw [hfind]
        simp [ih h.2]; omega

def effectiveBalance (height : Nat) (account : Account) : Int :=
  account.balance - getOffsetRent (getIndexSegment account.iD) height

def supply (accounts : List Account) (height : Nat) : Int :=
  (accounts.map (effectiveBalance height)).sum

theorem findAccount_iD {accounts : List Account} {iD : ByteArray} {a : Account}
    (h : findAccount accounts iD = some a) : a.iD = iD := by
  simp only [findAccount] at h
  have hp := List.find?_some h
  exact (bytesEqual_iff _ _).mp (by simpa using hp)

theorem loadAccount_eq (accounts : List Account) (iD : ByteArray) (height : Nat) :
    loadAccount accounts iD height =
      (findAccount accounts iD).map fun (a : Account) => { a with balance := effectiveBalance height a } := by
  show (findAccount accounts iD).map
      (fun (account : Account) => { account with balance := account.balance - getOffsetRent (getIndexSegment iD) height }) = _
  cases hf : findAccount accounts iD with
  | none => simp
  | some a =>
    have e := findAccount_iD hf
    simp [effectiveBalance, e]

theorem writeAccount_spec {account : Account} {height : Nat} {state : List Account × List ByteArray}
    (hs : Sorted state.1) :
    Sorted (writeAccount account height state).1 ∧
      supply (writeAccount account height state).1 height =
        supply state.1 height - (findAccount state.1 account.iD).elim 0 (effectiveBalance height) + account.balance := by
  refine ⟨sorted_upsertAccount hs, ?_⟩
  simp only [writeAccount, supply]
  rw [sum_upsertAccount _ hs]
  simp [effectiveBalance]

theorem getIndexSegment_lt (iD : ByteArray) : getIndexSegment iD < COUNT_SEGMENTS := by
  have h0 := (iD.data.getD 0 0).toNat_lt
  have h1 := (iD.data.getD 1 0).toNat_lt
  simp only [getIndexSegment, COUNT_SEGMENTS, SHIFT_INDEX_SEGMENT, COUNT_BITS_INDEX_SEGMENT] at *
  simp at *
  omega

theorem getOffsetRent_succ (indexSegment height : Nat) (h : indexSegment < COUNT_SEGMENTS) :
    getOffsetRent indexSegment (height + 1) =
      getOffsetRent indexSegment height + (if indexSegment = (height + 1) % COUNT_SEGMENTS then RENT_SWEEP else 0) := by
  simp only [getOffsetRent, RENT_SWEEP, RENT_PER_BYTE, LENGTH_ACCOUNT, COUNT_SEGMENTS, COUNT_BITS_INDEX_SEGMENT] at *
  simp at *
  split <;> omega

theorem changeBalance_spec {iD : ByteArray} {height : Nat} {value : Int} {countMax : Option Nat}
    {state state' : List Account × List ByteArray}
    (h : changeBalance iD height value countMax state = .ok state') :
    ∃ account : Account, state' = writeAccount account height state ∧ account.iD = iD ∧
      account.balance = (findAccount state.1 iD).elim 0 (effectiveBalance height) + value ∧
      (match findAccount state.1 iD with
       | some a => account.heightAccountCreated = a.heightAccountCreated ∧ account.nonce = a.nonce
       | none => account.heightAccountCreated = height ∧ account.nonce = 0) := by
  unfold changeBalance at h
  rw [loadAccount_eq] at h
  cases hf : findAccount state.1 iD with
  | some a =>
    simp [hf, bind, Except.bind, pure, Except.pure] at h
    have e := findAccount_iD hf
    exact ⟨_, h.symm, by simpa using e, by simp, by simp⟩
  | none =>
    simp [hf, bind, Except.bind, pure, Except.pure] at h
    split at h
    · split at h
      · simp at h
      · simp at h; exact ⟨_, h.symm, rfl, by simp, by simp⟩
    · simp at h; exact ⟨_, h.symm, rfl, by simp, by simp⟩

def storedOf (height : Nat) (account : Account) : Account :=
  { account with balance := account.balance + getOffsetRent (getIndexSegment account.iD) height }

theorem effectiveBalance_storedOf (height : Nat) (account : Account) :
    effectiveBalance height (storedOf height account) = account.balance := by
  simp [effectiveBalance, storedOf]

theorem findAccount_writeAccount {account : Account} {height : Nat} {state : List Account × List ByteArray}
    (hs : Sorted state.1) (iD : ByteArray) :
    findAccount (writeAccount account height state).1 iD =
      if bytesEqual account.iD iD then some (storedOf height account) else findAccount state.1 iD := by
  simp only [writeAccount]
  rw [findAccount_upsertAccount hs]
  rfl

def effOf (accounts : List Account) (iD : ByteArray) (height : Nat) : Int :=
  (findAccount accounts iD).elim 0 (effectiveBalance height)

def KeepsKey (height : Nat) : Option Account → Option Account → Prop
  | some a, some a' => a'.heightAccountCreated = a.heightAccountCreated ∧ a'.nonce = a.nonce
  | none, some a' => a'.heightAccountCreated = height ∧ a'.nonce = 0
  | none, none => True
  | some _, none => False

def Grows (height : Nat) (accounts accounts' : List Account) : Prop :=
  ∀ iD, effOf accounts iD height ≤ effOf accounts' iD height ∧
    KeepsKey height (findAccount accounts iD) (findAccount accounts' iD)

theorem keepsKey_refl (height : Nat) (o : Option Account) : KeepsKey height o o := by
  cases o <;> simp [KeepsKey]

theorem keepsKey_trans {height : Nat} {o1 o2 o3 : Option Account}
    (h1 : KeepsKey height o1 o2) (h2 : KeepsKey height o2 o3) : KeepsKey height o1 o3 := by
  cases o1 <;> cases o2 <;> cases o3 <;> simp_all [KeepsKey]

theorem grows_refl (height : Nat) (accounts : List Account) : Grows height accounts accounts :=
  fun _ => ⟨Int.le_refl _, keepsKey_refl _ _⟩

theorem grows_trans {height : Nat} {l1 l2 l3 : List Account}
    (h1 : Grows height l1 l2) (h2 : Grows height l2 l3) : Grows height l1 l3 :=
  fun iD => ⟨Int.le_trans (h1 iD).1 (h2 iD).1, keepsKey_trans (h1 iD).2 (h2 iD).2⟩

def credit : TXOutput → Int
  | .p2pkh value _ => if value > 0 then value else 0
  | _ => 0

theorem changeBalance_grows {iD : ByteArray} {height : Nat} {value : Int} {countMax : Option Nat}
    {state state' : List Account × List ByteArray} (hs : Sorted state.1) (hv : 0 < value)
    (h : changeBalance iD height value countMax state = .ok state') :
    Sorted state'.1 ∧ supply state'.1 height = supply state.1 height + value ∧ Grows height state.1 state'.1 := by
  obtain ⟨account, rfl, hid, hbal, hkey⟩ := changeBalance_spec h
  have hw := writeAccount_spec (account := account) (height := height) hs
  refine ⟨hw.1, ?_, ?_⟩
  · rw [hw.2, hbal, hid]; omega
  · intro iD'
    subst hid
    simp only [effOf]
    rw [findAccount_writeAccount hs]
    by_cases he : bytesEqual account.iD iD' = true
    · have e := (bytesEqual_iff _ _).mp he
      subst e
      rw [ite_eq_left he]
      cases hf : findAccount state.1 account.iD with
      | none =>
        rw [hf] at hkey hbal
        simp only [Option.elim, effectiveBalance_storedOf] at hbal ⊢
        refine ⟨by omega, ?_⟩
        simp only [KeepsKey, storedOf]; exact hkey
      | some a =>
        rw [hf] at hkey hbal
        simp only [Option.elim, effectiveBalance_storedOf] at hbal ⊢
        refine ⟨by omega, ?_⟩
        simp only [KeepsKey, storedOf]; exact hkey
    · rw [ite_eq_right he]
      exact ⟨Int.le_refl _, keepsKey_refl _ _⟩

theorem creditOutput_spec {height : Nat} {countMax : Option Nat} {state state' : List Account × List ByteArray}
    {tXOutput : TXOutput} (hs : Sorted state.1)
    (h : creditOutput height (fun _ => true) countMax state tXOutput = .ok state') :
    Sorted state'.1 ∧ supply state'.1 height = supply state.1 height + credit tXOutput ∧
      Grows height state.1 state'.1 := by
  cases tXOutput with
  | p2pkh value iDAccount =>
    simp only [creditOutput, Bool.and_true] at h
    by_cases hv : value > 0
    · simp [hv] at h
      have := changeBalance_grows hs hv h
      simp [credit, hv]; exact this
    · simp [hv, pure, Except.pure] at h
      subst h
      simp [credit, hv, grows_refl, hs]
  | tokenAnchor value anchor =>
    simp [creditOutput, pure, Except.pure] at h
    subst h
    simp [credit, grows_refl, hs]
  | other value script =>
    simp [creditOutput, pure, Except.pure] at h
    subst h
    simp [credit, grows_refl, hs]

theorem credits_spec {height : Nat} {countMax : Option Nat} :
    ∀ (outputs : List TXOutput) {state state' : List Account × List ByteArray}, Sorted state.1 →
      outputs.foldlM (creditOutput height (fun _ => true) countMax) state = .ok state' →
      Sorted state'.1 ∧ supply state'.1 height = supply state.1 height + (outputs.map credit).sum ∧
        Grows height state.1 state'.1
  | [], state, state', hs, h => by
    simp [List.foldlM, pure, Except.pure] at h
    subst h
    simp [hs, grows_refl]
  | o :: outputs, state, state', hs, h => by
    simp only [List.foldlM_cons] at h
    obtain ⟨mid, hmid, hrest⟩ := bind_eq_ok.mp h
    have h1 := creditOutput_spec hs hmid
    have h2 := credits_spec outputs h1.1 hrest
    refine ⟨h2.1, ?_, grows_trans h1.2.2 h2.2.2⟩
    rw [h2.2.1, h1.2.1]
    simp; omega

theorem spendTX_spec {account account' : Account} {tX : TXBToken} (h : account.spendTX tX = .ok account') :
    account.heightAccountCreated = tX.heightAccountCreated ∧ account.nonce = tX.nonce ∧
      account' = { account with nonce := account.nonce + 1, balance := account.balance - (tX.getValueOutputs + tX.fee) } := by
  unfold Account.spendTX at h
  by_cases h0 : account.balance = 0
  · simp [h0, bind, Except.bind] at h
  · by_cases h1 : account.heightAccountCreated ≠ tX.heightAccountCreated ∨ account.nonce ≠ tX.nonce
    · simp [h0, h1, bind, Except.bind] at h
    · simp only [not_or, Ne, Decidable.not_not] at h1
      by_cases h2 : account.balance < tX.getValueOutputs + tX.fee
      · simp [h0, h1, h2, bind, Except.bind] at h
      · simp [h0, h1, h2, pure, Except.pure] at h
        refine ⟨h1.1, h1.2, ?_⟩
        rw [← h, h1.1, h1.2]

theorem insertTX_coinbase_spec {crypto : Crypto} {height : Nat} {countMax : Option Nat}
    {state state' : List Account × List ByteArray} {tX : TXBToken} (hs : Sorted state.1)
    (h : insertTX crypto height (fun _ => true) countMax true state tX = .ok state') :
    Sorted state'.1 ∧ supply state'.1 height = supply state.1 height + (tX.tXOutputs.map credit).sum ∧
      Grows height state.1 state'.1 := by
  unfold insertTX at h
  by_cases hl : tX.isLockTimeValid height = true
  · simp [hl, bind, Except.bind] at h
    cases hf : tX.tXOutputs.foldlM (creditOutput height (fun _ => true) countMax) state with
    | error e => simp [hf] at h
    | ok mid =>
      simp [hf, pure, Except.pure] at h
      subst h
      exact credits_spec _ hs hf
  · simp [hl, bind, Except.bind] at h

theorem insertTX_spec {crypto : Crypto} {height : Nat} {countMax : Option Nat}
    {state state' : List Account × List ByteArray} {tX : TXBToken} (hs : Sorted state.1)
    (h : insertTX crypto height (fun _ => true) countMax false state tX = .ok state') :
    ∃ mid : List Account × List ByteArray, ∃ a : Account,
      Sorted mid.1 ∧ supply mid.1 height = supply state.1 height + (tX.tXOutputs.map credit).sum ∧
      Grows height state.1 mid.1 ∧
      findAccount mid.1 (crypto.hash160 tX.keyPublic) = some a ∧
      a.heightAccountCreated = tX.heightAccountCreated ∧ a.nonce = tX.nonce ∧
      state' = writeAccount
        { a with nonce := a.nonce + 1, balance := effectiveBalance height a - (tX.getValueOutputs + tX.fee) }
        height mid := by
  unfold insertTX at h
  by_cases hl : tX.isLockTimeValid height = true
  · simp [hl, bind, Except.bind] at h
    cases hf : tX.tXOutputs.foldlM (creditOutput height (fun _ => true) countMax) state with
    | error e => simp [hf] at h
    | ok mid =>
      simp [hf] at h
      rw [loadAccount_eq] at h
      cases ha : findAccount mid.1 (crypto.hash160 tX.keyPublic) with
      | none => simp [ha] at h
      | some a =>
        simp [ha] at h
        cases hsp : Account.spendTX { a with balance := effectiveBalance height a } tX with
        | error e => simp [hsp] at h
        | ok a' =>
          simp [hsp, pure, Except.pure] at h
          obtain ⟨hc, hn, rfl⟩ := spendTX_spec hsp
          have hc' : a.heightAccountCreated = tX.heightAccountCreated := by simpa using hc
          have hn' : a.nonce = tX.nonce := by simpa using hn
          have hcr := credits_spec _ hs hf
          exact ⟨mid, a, hcr.1, hcr.2.1, hcr.2.2, ha, hc', hn', h.symm⟩
  · simp [hl, bind, Except.bind] at h

theorem sorted_filter {accounts : List Account} (q : Account → Bool) (h : Sorted accounts) :
    Sorted (accounts.filter q) :=
  List.Pairwise.sublist (List.filter_sublist) h

theorem findAccount_filter {accounts : List Account} (q : Account → Bool) (h : Sorted accounts) (iD : ByteArray) :
    findAccount (accounts.filter q) iD = (findAccount accounts iD).filter q := by
  induction accounts with
  | nil => simp [findAccount]
  | cons head tail ih =>
    simp only [Sorted, List.pairwise_cons] at h
    by_cases he : bytesEqual head.iD iD = true
    · have e := (bytesEqual_iff _ _).mp he
      have hnone : findAccount tail iD = none := by
        apply findAccount_eq_none_of_lt
        intro x hx; rw [← e]; exact h.1 x hx
      have hnone' : findAccount (tail.filter q) iD = none := by
        rw [ih h.2, hnone]; rfl
      simp only [findAccount] at hnone hnone' ⊢
      by_cases hq : q head = true
      · simp [hq, List.find?, he, Option.filter]
      · simp [hq, List.find?, he, hnone', Option.filter]
    · simp only [Bool.not_eq_true] at he
      have ih := ih h.2
      simp only [findAccount] at ih ⊢
      by_cases hq : q head = true
      · simp [hq, List.find?, he, ih]
      · simp [hq, List.find?, he, ih]

def rentOne (offsetRent : Int) (account : Account) : Int :=
  if account.balance ≤ offsetRent then account.balance - offsetRent + RENT_SWEEP else RENT_SWEEP

theorem foldl_rent (offsetRent : Int) : ∀ (accounts : List Account) (r : Int),
    accounts.foldl
      (fun (rent : Int) (account : Account) =>
        if account.balance ≤ offsetRent then rent + account.balance - offsetRent + RENT_SWEEP else rent + RENT_SWEEP)
      r = r + (accounts.map (rentOne offsetRent)).sum
  | [], r => by simp
  | a :: l, r => by
    simp only [List.foldl_cons, List.map_cons, List.sum_cons]
    rw [foldl_rent offsetRent l]
    simp only [rentOne]
    split <;> omega

theorem sweep_supply (accounts : List Account) (height : Nat) :
    supply (sweep accounts ((height + 1) % COUNT_SEGMENTS) (height + 1)).1 (height + 1) =
      supply accounts height - (sweep accounts ((height + 1) % COUNT_SEGMENTS) (height + 1)).2 := by
  simp only [sweep, getAccountsSegment, supply]
  rw [foldl_rent]
  induction accounts with
  | nil => simp
  | cons a l ih =>
    have hoff := getOffsetRent_succ (getIndexSegment a.iD) height (getIndexSegment_lt a.iD)
    by_cases hi : getIndexSegment a.iD = (height + 1) % COUNT_SEGMENTS
    · rw [ite_eq_left hi] at hoff
      rw [← hi] at ih ⊢
      by_cases hb : a.balance ≤ getOffsetRent (getIndexSegment a.iD) (height + 1)
      · simp [hb, effectiveBalance, rentOne] at ih ⊢
        omega
      · simp [hb, effectiveBalance, rentOne] at ih ⊢
        omega
    · rw [ite_eq_right hi] at hoff
      simp [hi, effectiveBalance] at ih ⊢
      omega

theorem finishBlock_supply (accounts : List Account) (iDsWritten : List ByteArray) (height : Nat) :
    supply (finishBlock accounts iDsWritten height) height = supply accounts height := by
  simp only [finishBlock, supply]
  induction accounts with
  | nil => simp
  | cons a l ih =>
    by_cases hq : (iDsWritten.any (bytesEqual · a.iD) && a.balance - getOffsetRent (getIndexSegment a.iD) height == 0) = true
    · rw [List.filter_cons_of_neg (by simp [hq])]
      have hz : effectiveBalance height a = 0 := by
        simp only [Bool.and_eq_true, beq_iff_eq] at hq
        simp [effectiveBalance, hq.2]
      simp only [List.map_cons, List.sum_cons]
      omega
    · rw [List.filter_cons_of_pos (by simp only [Bool.not_eq_true] at hq; simp [hq])]
      simp only [List.map_cons, List.sum_cons]
      omega

theorem foldlM_forall {α β ε : Type} (P : α → Prop) (f : β → α → Except ε β)
    (hf : ∀ b a b', f b a = .ok b' → P a) :
    ∀ (l : List α) (b b' : β), l.foldlM f b = .ok b' → ∀ a ∈ l, P a
  | [], _, _, _ => by simp
  | a :: l, b, b', h => by
    simp only [List.foldlM_cons] at h
    obtain ⟨mid, hmid, hrest⟩ := bind_eq_ok.mp h
    intro x hx
    rcases List.mem_cons.mp hx with rfl | hx
    · exact hf _ _ _ hmid
    · exact foldlM_forall P f hf l mid b' hrest x hx

theorem foldlM_sum {α ε : Type} (g : α → Int) (f : Int → α → Except ε Int)
    (hf : ∀ b a b', f b a = .ok b' → b' = b + g a) :
    ∀ (l : List α) (b b' : Int), l.foldlM f b = .ok b' → b' = b + (l.map g).sum
  | [], b, b', h => by simp [pure, Except.pure] at h; simp [h]
  | a :: l, b, b', h => by
    simp only [List.foldlM_cons] at h
    obtain ⟨mid, hmid, hrest⟩ := bind_eq_ok.mp h
    have h1 := hf _ _ _ hmid
    have h2 := foldlM_sum g f hf l mid b' hrest
    simp only [List.map_cons, List.sum_cons]
    omega

theorem foldl_sum {α : Type} (g : α → Int) (f : Int → α → Int) (hf : ∀ b a, f b a = b + g a) :
    ∀ (l : List α) (b : Int), l.foldl f b = b + (l.map g).sum
  | [], b => by simp
  | a :: l, b => by
    simp only [List.foldl_cons, List.map_cons, List.sum_cons]
    rw [foldl_sum g f hf l, hf]
    omega

def p2pkhValue : TXOutput → Int
  | .p2pkh value _ => value
  | _ => 0

theorem getValueOutputs_eq (tX : TXBToken) : tX.getValueOutputs = (tX.tXOutputs.map p2pkhValue).sum := by
  unfold TXBToken.getValueOutputs
  rw [foldl_sum p2pkhValue _ (by intro b o; cases o <;> simp [p2pkhValue])]
  simp

theorem credit_sum_eq {outputs : List TXOutput} (h : ∀ o ∈ outputs, 0 ≤ p2pkhValue o) :
    (outputs.map credit).sum = (outputs.map p2pkhValue).sum := by
  induction outputs with
  | nil => simp
  | cons o l ih =>
    simp only [List.map_cons, List.sum_cons]
    rw [ih (fun x hx => h x (List.mem_cons_of_mem _ hx))]
    have ho := h o List.mem_cons_self
    cases o with
    | p2pkh v _ =>
      simp only [credit, p2pkhValue] at ho ⊢
      split <;> omega
    | tokenAnchor v _ => simp [credit, p2pkhValue]
    | other v _ => simp [credit, p2pkhValue]

theorem verifyTX_spec {crypto : Crypto} {iDToken : ByteArray} {isCoinbase : Bool} {tX : TXBToken}
    (h : verifyTX crypto iDToken isCoinbase tX = .ok ()) :
    (∀ o ∈ tX.tXOutputs, 0 ≤ p2pkhValue o) ∧
      (isCoinbase = false → crypto.verifySignature (iDToken ++ tX.serializeUnsigned) tX.keyPublic tX.signature = true) := by
  unfold verifyTX at h
  by_cases hfee : tX.fee < 0 ∨ tX.fee > SUPPLY_MAX
  · simp [hfee, bind, Except.bind] at h
  · simp only [hfee, ite_false] at h
    obtain ⟨_, hfold, hsig⟩ := bind_eq_ok.mp h
    constructor
    · apply foldlM_forall (fun o => 0 ≤ p2pkhValue o) _ _ _ _ _ hfold
      intro b o b' hb
      cases o with
      | p2pkh v _ =>
        simp only at hb
        by_cases hv : v < 0 ∨ v > SUPPLY_MAX - b
        · simp [hv] at hb
        · simp only [p2pkhValue]; omega
      | tokenAnchor v _ => simp [p2pkhValue]
      | other v _ => simp [p2pkhValue]
    · intro hc
      subst hc
      by_cases hv : crypto.verifySignature (iDToken ++ tX.serializeUnsigned) tX.keyPublic tX.signature = true
      · exact hv
      · simp [hv] at hsig

theorem verifyBlock_spec {crypto : Crypto} {iDToken : ByteArray} {block : Block}
    (h : verifyBlock crypto iDToken block = .ok ()) :
    ∃ coinbase tXs, block.tXs = coinbase :: tXs ∧ verifyTX crypto iDToken true coinbase = .ok () ∧
      ∀ tX ∈ tXs, verifyTX crypto iDToken false tX = .ok () := by
  unfold verifyBlock at h
  split at h
  · simp at h
  · rename_i coinbase tXs heq
    obtain ⟨u, hcb, hrest⟩ := bind_eq_ok.mp h
    obtain ⟨_, hfold, _⟩ := bind_eq_ok.mp hrest
    refine ⟨coinbase, tXs, heq, hcb, ?_⟩
    apply foldlM_forall (fun tX => verifyTX crypto iDToken false tX = .ok ()) _ _ _ _ _ hfold
    intro b tX b' hb
    obtain ⟨y, hy, _⟩ := bind_eq_ok.mp hb
    exact hy

theorem verifyCoinbase_spec {block : Block} {rent : Int} (h : verifyCoinbase block rent = .ok ()) :
    ∃ coinbase tXs, block.tXs = coinbase :: tXs ∧
      getBlockReward block.header.height + (tXs.map TXBToken.fee).sum + rent = coinbase.getValueOutputs := by
  unfold verifyCoinbase at h
  split at h
  · simp at h
  · rename_i coinbase tXs heq
    obtain ⟨fee, hfold, hcheck⟩ := bind_eq_ok.mp h
    have hfee := foldlM_sum TXBToken.fee _ (by
      intro b tX b' hb
      by_cases hv : tX.fee > SUPPLY_MAX - b
      · simp [hv] at hb
      · simp [hv, pure, Except.pure] at hb; omega) _ _ _ hfold
    refine ⟨coinbase, tXs, heq, ?_⟩
    by_cases hc : getBlockReward block.header.height + fee + rent ≠ coinbase.getValueOutputs
    · simp [hc] at hcheck
    · simp only [ne_eq, Decidable.not_not] at hc
      rw [← hc, hfee]; omega

theorem insertTX_supply {crypto : Crypto} {iDToken : ByteArray} {height : Nat} {countMax : Option Nat}
    {state state' : List Account × List ByteArray} {tX : TXBToken} (hs : Sorted state.1)
    (hv : verifyTX crypto iDToken false tX = .ok ())
    (h : insertTX crypto height (fun _ => true) countMax false state tX = .ok state') :
    Sorted state'.1 ∧ supply state'.1 height = supply state.1 height - tX.fee := by
  obtain ⟨mid, a, hsm, hsup, _, hfa, _, _, rfl⟩ := insertTX_spec hs h
  have hw := writeAccount_spec
    (account := { a with nonce := a.nonce + 1, balance := effectiveBalance height a - (tX.getValueOutputs + tX.fee) })
    (height := height) hsm
  refine ⟨hw.1, ?_⟩
  rw [hw.2]
  have hid : a.iD = crypto.hash160 tX.keyPublic := findAccount_iD hfa
  have hfa' : findAccount mid.1 a.iD = some a := by rw [hid]; exact hfa
  simp only [hfa', Option.elim]
  rw [hsup, credit_sum_eq (verifyTX_spec hv).1, ← getValueOutputs_eq]
  omega

theorem insertTXs_rest_supply {crypto : Crypto} {iDToken : ByteArray} {height : Nat} {countMax : Option Nat} :
    ∀ (tXs : List TXBToken) {state state' : List Account × List ByteArray}, Sorted state.1 →
      (∀ tX ∈ tXs, verifyTX crypto iDToken false tX = .ok ()) →
      tXs.foldlM (insertTX crypto height (fun _ => true) countMax false) state = .ok state' →
      Sorted state'.1 ∧ supply state'.1 height = supply state.1 height - (tXs.map TXBToken.fee).sum
  | [], state, state', hs, _, h => by
    simp [List.foldlM, pure, Except.pure] at h
    subst h
    simp [hs]
  | tX :: tXs, state, state', hs, hv, h => by
    simp only [List.foldlM_cons] at h
    obtain ⟨mid, hmid, hrest⟩ := bind_eq_ok.mp h
    have h1 := insertTX_supply hs (hv tX List.mem_cons_self) hmid
    have h2 := insertTXs_rest_supply tXs h1.1 (fun x hx => hv x (List.mem_cons_of_mem _ hx)) hrest
    refine ⟨h2.1, ?_⟩
    rw [h2.2, h1.2]
    simp only [List.map_cons, List.sum_cons]
    omega

theorem insertTXs_supply {crypto : Crypto} {iDToken : ByteArray} {accounts : List Account} {block : Block}
    {height : Nat} {result : List Account × Int} (hs : Sorted accounts)
    (hheight : block.header.height = height + 1) (hvb : verifyBlock crypto iDToken block = .ok ())
    (h : insertTXs crypto accounts block (fun _ => true) true = .ok result) :
    Sorted result.1 ∧ ∃ coinbase tXs, block.tXs = coinbase :: tXs ∧
      supply result.1 (height + 1) =
        supply accounts height - result.2 + (coinbase.tXOutputs.map p2pkhValue).sum - (tXs.map TXBToken.fee).sum := by
  obtain ⟨coinbase, tXs, htxs, hvc, hvr⟩ := verifyBlock_spec hvb
  unfold insertTXs at h
  simp only [hheight, htxs, ite_true] at h
  generalize hsw : sweep accounts ((height + 1) % COUNT_SEGMENTS) (height + 1) = sw at h
  obtain ⟨swept, rent⟩ := sw
  have hsup := sweep_supply accounts height
  rw [hsw] at hsup
  have hss : Sorted swept := by
    have : swept = (sweep accounts ((height + 1) % COUNT_SEGMENTS) (height + 1)).1 := by rw [hsw]
    rw [this]; exact sorted_filter _ hs
  simp only at h
  obtain ⟨state1, h1, hrest⟩ := bind_eq_ok.mp h
  obtain ⟨state2, h2, hfin⟩ := bind_eq_ok.mp hrest
  simp [pure, Except.pure] at hfin
  subst hfin
  have c1 := insertTX_coinbase_spec (state := (swept, [])) hss h1
  have c2 := insertTXs_rest_supply tXs c1.1 hvr h2
  refine ⟨sorted_filter _ c2.1, coinbase, tXs, htxs, ?_⟩
  simp only [finishBlock_supply]
  rw [c2.2, c1.2.1, credit_sum_eq (verifyTX_spec hvc).1]
  simp only at hsup ⊢
  rw [hsup]

theorem insertBlock_supply {crypto : Crypto} {iDToken : ByteArray} {accounts accounts' : List Account}
    {block : Block} {height : Nat} (hs : Sorted accounts) (hheight : block.header.height = height + 1)
    (hvb : verifyBlock crypto iDToken block = .ok ()) (h : insertBlock crypto accounts block = .ok accounts') :
    Sorted accounts' ∧ supply accounts' (height + 1) = supply accounts height + getBlockReward (height + 1) := by
  unfold insertBlock at h
  obtain ⟨result, hins, hrest⟩ := bind_eq_ok.mp h
  obtain ⟨rows, rent⟩ := result
  simp only at hrest
  obtain ⟨_, hcb, hrest⟩ := bind_eq_ok.mp hrest
  obtain ⟨_, _, hfin⟩ := bind_eq_ok.mp hrest
  simp [pure, Except.pure] at hfin
  subst hfin
  obtain ⟨hsorted, coinbase, tXs, htxs, hsup⟩ := insertTXs_supply hs hheight hvb hins
  obtain ⟨coinbase', tXs', htxs', hcoin⟩ := verifyCoinbase_spec hcb
  rw [htxs] at htxs'
  simp only [List.cons.injEq] at htxs'
  obtain ⟨rfl, rfl⟩ := htxs'
  refine ⟨hsorted, ?_⟩
  simp only at hsup
  rw [hsup, ← getValueOutputs_eq, ← hcoin, hheight]
  omega

def acceptBlock (crypto : Crypto) (iDToken : ByteArray) (accounts : List Account) (block : Block) :
    Except String (List Account) := do
  verifyBlock crypto iDToken block
  insertBlock crypto accounts block

def acceptChainFrom (crypto : Crypto) (iDToken : ByteArray) :
    Nat → List Account → List Block → Except String (List Account)
  | _, accounts, [] => pure accounts
  | height, accounts, block :: blocks => do
    if block.header.height ≠ height + 1 then
      throw "Block at a wrong height."
    let accounts ← acceptBlock crypto iDToken accounts block
    acceptChainFrom crypto iDToken (height + 1) accounts blocks

def acceptChain (crypto : Crypto) (iDToken : ByteArray) (blocks : List Block) : Except String (List Account) :=
  acceptChainFrom crypto iDToken 0 [] blocks

def emission : Nat → Int
  | 0 => 0
  | height + 1 => emission height + getBlockReward (height + 1)

theorem acceptBlock_supply {crypto : Crypto} {iDToken : ByteArray} {accounts accounts' : List Account}
    {block : Block} {height : Nat} (hs : Sorted accounts) (hheight : block.header.height = height + 1)
    (h : acceptBlock crypto iDToken accounts block = .ok accounts') :
    Sorted accounts' ∧ supply accounts' (height + 1) = supply accounts height + getBlockReward (height + 1) := by
  unfold acceptBlock at h
  obtain ⟨u, hvb, hins⟩ := bind_eq_ok.mp h
  exact insertBlock_supply hs hheight hvb hins

theorem acceptChainFrom_supply {crypto : Crypto} {iDToken : ByteArray} :
    ∀ (blocks : List Block) (height : Nat) (accounts accounts' : List Account), Sorted accounts →
      supply accounts height = emission height →
      acceptChainFrom crypto iDToken height accounts blocks = .ok accounts' →
      supply accounts' (height + blocks.length) = emission (height + blocks.length)
  | [], height, accounts, accounts', _, hsup, h => by
    simp [acceptChainFrom, pure, Except.pure] at h
    subst h
    simpa using hsup
  | block :: blocks, height, accounts, accounts', hs, hsup, h => by
    unfold acceptChainFrom at h
    by_cases hh : block.header.height ≠ height + 1
    · simp [hh, bind, Except.bind] at h
    · simp only [ne_eq, Decidable.not_not] at hh
      simp only [hh, ne_eq, not_true_eq_false, ite_false] at h
      obtain ⟨mid, hacc, hrest⟩ := bind_eq_ok.mp h
      have h1 := acceptBlock_supply hs hh hacc
      have h2 := acceptChainFrom_supply blocks (height + 1) mid accounts' h1.1
        (by rw [h1.2, hsup]; rfl) hrest
      simp only [List.length_cons]
      rw [show height + (blocks.length + 1) = height + 1 + blocks.length by omega]
      exact h2

theorem supply_eq_emission {crypto : Crypto} {iDToken : ByteArray} {blocks : List Block} {accounts : List Account}
    (h : acceptChain crypto iDToken blocks = .ok accounts) :
    supply accounts blocks.length = emission blocks.length := by
  have := acceptChainFrom_supply blocks 0 [] accounts (by simp [Sorted]) (by simp [supply, emission]) h
  simpa using this

def rentCharge (accounts : List Account) (iD : ByteArray) (height : Nat) : Int :=
  if getIndexSegment iD = (height + 1) % COUNT_SEGMENTS then min (effOf accounts iD height) RENT_SWEEP else 0

theorem sweep_effOf {accounts : List Account} (hs : Sorted accounts) (height : Nat) (iD : ByteArray) :
    effOf (sweep accounts ((height + 1) % COUNT_SEGMENTS) (height + 1)).1 iD (height + 1) =
      effOf accounts iD height - rentCharge accounts iD height := by
  simp only [sweep, effOf, rentCharge]
  rw [findAccount_filter _ hs]
  cases hf : findAccount accounts iD with
  | none =>
    simp only [Option.filter, Option.elim]
    split <;> simp [RENT_SWEEP, RENT_PER_BYTE, LENGTH_ACCOUNT] <;> omega
  | some a =>
    have e := findAccount_iD hf
    subst e
    have hoff := getOffsetRent_succ (getIndexSegment a.iD) height (getIndexSegment_lt a.iD)
    by_cases hi : getIndexSegment a.iD = (height + 1) % COUNT_SEGMENTS
    · rw [ite_eq_left hi] at hoff
      rw [← hi]
      by_cases hb : a.balance ≤ getOffsetRent (getIndexSegment a.iD) (height + 1)
      · simp [Option.filter, Option.elim, hb, effectiveBalance]
        simp only [RENT_SWEEP, RENT_PER_BYTE, LENGTH_ACCOUNT] at hoff ⊢
        omega
      · simp [Option.filter, Option.elim, hb, effectiveBalance]
        simp only [RENT_SWEEP, RENT_PER_BYTE, LENGTH_ACCOUNT] at hoff ⊢
        omega
    · rw [ite_eq_right hi] at hoff
      simp [Option.filter, Option.elim, hi, effectiveBalance]
      omega

theorem finishBlock_effOf {accounts : List Account} (hs : Sorted accounts) (iDsWritten : List ByteArray)
    (height : Nat) (iD : ByteArray) :
    effOf (finishBlock accounts iDsWritten height) iD height = effOf accounts iD height := by
  simp only [finishBlock, effOf]
  rw [findAccount_filter _ hs]
  cases hf : findAccount accounts iD with
  | none => simp [Option.filter]
  | some a =>
    by_cases hq : (iDsWritten.any (bytesEqual · a.iD) && a.balance - getOffsetRent (getIndexSegment a.iD) height == 0) = true
    · simp only [Bool.and_eq_true, beq_iff_eq] at hq
      simp [Option.filter, Option.elim, hq, effectiveBalance]
    · simp [Option.filter, Option.elim, hq]

theorem insertTX_effOf_other {crypto : Crypto} {height : Nat} {countMax : Option Nat}
    {state state' : List Account × List ByteArray} {tX : TXBToken} {iD : ByteArray} (hs : Sorted state.1)
    (hne : crypto.hash160 tX.keyPublic ≠ iD)
    (h : insertTX crypto height (fun _ => true) countMax false state tX = .ok state') :
    Sorted state'.1 ∧ effOf state.1 iD height ≤ effOf state'.1 iD height := by
  obtain ⟨mid, a, hsm, _, hgrow, hfa, _, _, rfl⟩ := insertTX_spec hs h
  refine ⟨(writeAccount_spec hsm).1, ?_⟩
  have hid : a.iD = crypto.hash160 tX.keyPublic := findAccount_iD hfa
  have hb : bytesEqual a.iD iD = false := by
    cases hb : bytesEqual a.iD iD
    · rfl
    · exact absurd (hid ▸ (bytesEqual_iff _ _).mp hb) hne
  have : effOf (writeAccount { a with nonce := a.nonce + 1, balance := effectiveBalance height a - (tX.getValueOutputs + tX.fee) } height mid).1 iD height = effOf mid.1 iD height := by
    simp only [effOf]
    rw [findAccount_writeAccount hsm]
    simp [hb]
  rw [this]
  exact (hgrow iD).1

theorem insertTXs_rest_effOf {crypto : Crypto} {height : Nat} {countMax : Option Nat} {iD : ByteArray} :
    ∀ (tXs : List TXBToken) {state state' : List Account × List ByteArray}, Sorted state.1 →
      (∀ tX ∈ tXs, crypto.hash160 tX.keyPublic ≠ iD) →
      tXs.foldlM (insertTX crypto height (fun _ => true) countMax false) state = .ok state' →
      Sorted state'.1 ∧ effOf state.1 iD height ≤ effOf state'.1 iD height
  | [], state, state', hs, _, h => by
    simp [List.foldlM, pure, Except.pure] at h
    subst h
    exact ⟨hs, Int.le_refl _⟩
  | tX :: tXs, state, state', hs, hne, h => by
    simp only [List.foldlM_cons] at h
    obtain ⟨mid, hmid, hrest⟩ := bind_eq_ok.mp h
    have h1 := insertTX_effOf_other hs (hne tX List.mem_cons_self) hmid
    have h2 := insertTXs_rest_effOf tXs h1.1 (fun x hx => hne x (List.mem_cons_of_mem _ hx)) hrest
    exact ⟨h2.1, Int.le_trans h1.2 h2.2⟩

theorem signed_debit {crypto : Crypto} {iDToken : ByteArray} {accounts accounts' : List Account}
    {block : Block} {height : Nat} (hs : Sorted accounts) (hheight : block.header.height = height + 1)
    (h : acceptBlock crypto iDToken accounts block = .ok accounts') (iD : ByteArray)
    (hfall : effOf accounts' iD (height + 1) < effOf accounts iD height - rentCharge accounts iD height) :
    ∃ tX ∈ block.tXs.tail, crypto.hash160 tX.keyPublic = iD ∧
      crypto.verifySignature (iDToken ++ tX.serializeUnsigned) tX.keyPublic tX.signature = true := by
  unfold acceptBlock at h
  obtain ⟨u, hvb, hins⟩ := bind_eq_ok.mp h
  obtain ⟨coinbase, tXs, htxs, _, hvr⟩ := verifyBlock_spec hvb
  rw [htxs]
  simp only [List.tail_cons]
  by_cases hex : ∃ tX ∈ tXs, crypto.hash160 tX.keyPublic = iD
  · obtain ⟨tX, hmem, hid⟩ := hex
    exact ⟨tX, hmem, hid, (verifyTX_spec (hvr tX hmem)).2 rfl⟩
  · exfalso
    have hne : ∀ tX ∈ tXs, crypto.hash160 tX.keyPublic ≠ iD := fun tX hmem e => hex ⟨tX, hmem, e⟩
    unfold insertBlock at hins
    obtain ⟨result, hres, hrest⟩ := bind_eq_ok.mp hins
    obtain ⟨rows, rent⟩ := result
    simp only at hrest
    obtain ⟨_, _, hrest⟩ := bind_eq_ok.mp hrest
    obtain ⟨_, _, hfin⟩ := bind_eq_ok.mp hrest
    simp [pure, Except.pure] at hfin
    subst hfin
    unfold insertTXs at hres
    simp only [hheight, htxs, ite_true] at hres
    generalize hsw : sweep accounts ((height + 1) % COUNT_SEGMENTS) (height + 1) = sw at hres
    obtain ⟨swept, rent'⟩ := sw
    have hsweep := sweep_effOf hs height iD
    rw [hsw] at hsweep
    have hss : Sorted swept := by
      have : swept = (sweep accounts ((height + 1) % COUNT_SEGMENTS) (height + 1)).1 := by rw [hsw]
      rw [this]; exact sorted_filter _ hs
    simp only at hres
    obtain ⟨state1, h1, hrest⟩ := bind_eq_ok.mp hres
    obtain ⟨state2, h2, hfin⟩ := bind_eq_ok.mp hrest
    simp [pure, Except.pure] at hfin
    obtain ⟨rfl, rfl⟩ := hfin
    have c1 := insertTX_coinbase_spec (state := (swept, [])) hss h1
    have c2 := insertTXs_rest_effOf tXs c1.1 hne h2
    have hfin := finishBlock_effOf c2.1 state2.2 (height + 1) iD
    have hc1 := (c1.2.2 iD).1
    simp only at hsweep hc1
    omega

abbrev EffectKey := ByteArray × Nat × Nat

def effectKey (crypto : Crypto) (tX : TXBToken) : EffectKey :=
  (crypto.hash160 tX.keyPublic, tX.heightAccountCreated, tX.nonce)

def chainEffects (crypto : Crypto) (blocks : List Block) : List EffectKey :=
  blocks.flatMap fun (block : Block) => block.tXs.tail.map (effectKey crypto)

def KeyBelow (e : EffectKey) (a : Account) : Prop :=
  e.2.1 < a.heightAccountCreated ∨ (e.2.1 = a.heightAccountCreated ∧ e.2.2 < a.nonce)

def EffInv (height : Nat) (accounts : List Account) (effects : List EffectKey) : Prop :=
  (∀ a ∈ accounts, a.heightAccountCreated ≤ height) ∧ effects.Nodup ∧
    ∀ e ∈ effects, e.2.1 ≤ height ∧
      match findAccount accounts e.1 with
      | some a => KeyBelow e a
      | none => e.2.1 < height

def EffInvNext (height : Nat) (accounts : List Account) (effects : List EffectKey) : Prop :=
  (∀ a ∈ accounts, a.heightAccountCreated < height) ∧ effects.Nodup ∧
    ∀ e ∈ effects, e.2.1 < height ∧
      match findAccount accounts e.1 with
      | some a => KeyBelow e a
      | none => True

theorem findAccount_self {accounts : List Account} (hs : Sorted accounts) {x : Account} (hx : x ∈ accounts) :
    findAccount accounts x.iD = some x := by
  induction accounts with
  | nil => simp at hx
  | cons head tail ih =>
    simp only [Sorted, List.pairwise_cons] at hs
    rcases List.mem_cons.mp hx with rfl | hx
    · simp [findAccount, List.find?, (bytesEqual_iff _ _).mpr rfl]
    · have hb : bytesEqual head.iD x.iD = false := by
        cases hb : bytesEqual head.iD x.iD
        · rfl
        · exact absurd ((bytesEqual_iff _ _).mp hb) (ne_of_isLessThan (hs.1 x hx))
      have := ih hs.2 hx
      simp only [findAccount] at this ⊢
      simp [List.find?, hb, this]

theorem mem_of_findAccount {accounts : List Account} {iD : ByteArray} {a : Account}
    (h : findAccount accounts iD = some a) : a ∈ accounts :=
  List.mem_of_find?_eq_some h

theorem bound_of_grows {height : Nat} {accounts accounts' : List Account} (hs' : Sorted accounts')
    (hb : ∀ a ∈ accounts, a.heightAccountCreated ≤ height) (hg : Grows height accounts accounts') :
    ∀ a ∈ accounts', a.heightAccountCreated ≤ height := by
  intro x hx
  have hk := (hg x.iD).2
  rw [findAccount_self hs' hx] at hk
  cases hf : findAccount accounts x.iD with
  | none => rw [hf] at hk; simp [KeepsKey] at hk; omega
  | some old => rw [hf] at hk; simp [KeepsKey] at hk; rw [hk.1]; exact hb old (mem_of_findAccount hf)

theorem effInv_grows {height : Nat} {accounts accounts' : List Account} {effects : List EffectKey}
    (hs' : Sorted accounts') (hi : EffInv height accounts effects) (hg : Grows height accounts accounts') :
    EffInv height accounts' effects := by
  refine ⟨bound_of_grows hs' hi.1 hg, hi.2.1, ?_⟩
  intro e he
  obtain ⟨hle, hm⟩ := hi.2.2 e he
  refine ⟨hle, ?_⟩
  have hk := (hg e.1).2
  cases hf : findAccount accounts e.1 with
  | none =>
    rw [hf] at hm hk
    cases hf' : findAccount accounts' e.1 with
    | none => simpa using hm
    | some a' =>
      rw [hf'] at hk
      simp only [KeepsKey] at hk
      simp only [KeyBelow, hk.1]
      left; exact hm
  | some a =>
    rw [hf] at hm hk
    cases hf' : findAccount accounts' e.1 with
    | none => rw [hf'] at hk; simp [KeepsKey] at hk
    | some a' =>
      rw [hf'] at hk
      simp only [KeepsKey] at hk
      simp only [KeyBelow, hk.1, hk.2]
      exact hm

theorem effInv_sweep {height : Nat} {accounts : List Account} {effects : List EffectKey} (hs : Sorted accounts)
    (hi : EffInvNext height accounts effects) (indexSegment : Nat) :
    EffInv height (sweep accounts indexSegment height).1 effects := by
  refine ⟨?_, hi.2.1, ?_⟩
  · intro a ha
    simp only [sweep] at ha
    exact Nat.le_of_lt (hi.1 a (List.mem_filter.mp ha).1)
  · intro e he
    obtain ⟨hlt, hm⟩ := hi.2.2 e he
    refine ⟨Nat.le_of_lt hlt, ?_⟩
    simp only [sweep]
    rw [findAccount_filter _ hs]
    cases hf : findAccount accounts e.1 with
    | none => simpa [Option.filter] using hlt
    | some a =>
      rw [hf] at hm
      simp only at hm
      simp only [Option.filter]
      split <;> simp_all

theorem effInv_finish {height : Nat} {accounts : List Account} {effects : List EffectKey} (hs : Sorted accounts)
    (hi : EffInv height accounts effects) (iDsWritten : List ByteArray) :
    EffInvNext (height + 1) (finishBlock accounts iDsWritten height) effects := by
  refine ⟨?_, hi.2.1, ?_⟩
  · intro a ha
    simp only [finishBlock] at ha
    exact Nat.lt_succ_of_le (hi.1 a (List.mem_filter.mp ha).1)
  · intro e he
    obtain ⟨hle, hm⟩ := hi.2.2 e he
    refine ⟨Nat.lt_succ_of_le hle, ?_⟩
    simp only [finishBlock]
    rw [findAccount_filter _ hs]
    cases hf : findAccount accounts e.1 with
    | none => simp [Option.filter]
    | some a =>
      rw [hf] at hm
      simp only at hm
      simp only [Option.filter]
      split <;> simp_all

theorem effInv_insertTX {crypto : Crypto} {height : Nat} {countMax : Option Nat}
    {state state' : List Account × List ByteArray} {tX : TXBToken} {effects : List EffectKey}
    (hs : Sorted state.1) (hi : EffInv height state.1 effects)
    (h : insertTX crypto height (fun _ => true) countMax false state tX = .ok state') :
    Sorted state'.1 ∧ EffInv height state'.1 (effects ++ [effectKey crypto tX]) := by
  obtain ⟨mid, a, hsm, _, hgrow, hfa, hc, hn, rfl⟩ := insertTX_spec hs h
  have him := effInv_grows hsm hi hgrow
  have hw := (writeAccount_spec
    (account := { a with nonce := a.nonce + 1, balance := effectiveBalance height a - (tX.getValueOutputs + tX.fee) })
    (height := height) hsm).1
  have hid : a.iD = crypto.hash160 tX.keyPublic := findAccount_iD hfa
  refine ⟨hw, ?_, ?_, ?_⟩
  · intro x hx
    simp only [writeAccount] at hx
    rcases mem_upsertAccount hx with rfl | hx
    · exact him.1 a (mem_of_findAccount hfa)
    · exact him.1 x hx
  · rw [List.nodup_append]
    refine ⟨him.2.1, by simp, ?_⟩
    intro e he k hk
    simp only [List.mem_singleton] at hk
    subst hk
    intro heq
    obtain ⟨_, hm⟩ := him.2.2 e he
    rw [heq] at hm
    simp only [effectKey] at hm
    rw [hfa] at hm
    simp only [KeyBelow, hc, hn] at hm
    omega
  · intro e he
    rw [findAccount_writeAccount hsm]
    rcases List.mem_append.mp he with he | he
    · obtain ⟨hle, hm⟩ := him.2.2 e he
      refine ⟨hle, ?_⟩
      by_cases hb : bytesEqual a.iD e.1 = true
      · have e1 := (bytesEqual_iff _ _).mp hb
        simp only [hb, ite_true, storedOf]
        rw [← e1, findAccount_self hsm (mem_of_findAccount hfa)] at hm
        simp only [KeyBelow] at hm ⊢
        omega
      · simp only [Bool.not_eq_true] at hb
        simp only [hb]
        exact hm
    · simp only [List.mem_singleton] at he
      subst he
      have hb : bytesEqual a.iD (effectKey crypto tX).1 = true := by
        simp [effectKey, hid, (bytesEqual_iff _ _).mpr rfl]
      refine ⟨?_, ?_⟩
      · simp only [effectKey]; rw [← hc]; exact him.1 a (mem_of_findAccount hfa)
      · rw [ite_eq_left hb]
        simp only [storedOf, KeyBelow, effectKey]
        omega

theorem effInv_rest {crypto : Crypto} {height : Nat} {countMax : Option Nat} :
    ∀ (tXs : List TXBToken) {state state' : List Account × List ByteArray} {effects : List EffectKey},
      Sorted state.1 → EffInv height state.1 effects →
      tXs.foldlM (insertTX crypto height (fun _ => true) countMax false) state = .ok state' →
      Sorted state'.1 ∧ EffInv height state'.1 (effects ++ tXs.map (effectKey crypto))
  | [], state, state', effects, hs, hi, h => by
    simp [List.foldlM, pure, Except.pure] at h
    subst h
    simpa using And.intro hs hi
  | tX :: tXs, state, state', effects, hs, hi, h => by
    simp only [List.foldlM_cons] at h
    obtain ⟨mid, hmid, hrest⟩ := bind_eq_ok.mp h
    have h1 := effInv_insertTX hs hi hmid
    have h2 := effInv_rest tXs h1.1 h1.2 hrest
    simpa using h2

theorem effInv_insertBlock {crypto : Crypto} {iDToken : ByteArray} {accounts accounts' : List Account}
    {block : Block} {height : Nat} {effects : List EffectKey} (hs : Sorted accounts)
    (hheight : block.header.height = height + 1) (hvb : verifyBlock crypto iDToken block = .ok ())
    (hi : EffInvNext (height + 1) accounts effects) (h : insertBlock crypto accounts block = .ok accounts') :
    Sorted accounts' ∧ EffInvNext (height + 2) accounts' (effects ++ block.tXs.tail.map (effectKey crypto)) := by
  obtain ⟨coinbase, tXs, htxs, _, _⟩ := verifyBlock_spec hvb
  unfold insertBlock at h
  obtain ⟨result, hres, hrest⟩ := bind_eq_ok.mp h
  obtain ⟨rows, rent⟩ := result
  simp only at hrest
  obtain ⟨_, _, hrest⟩ := bind_eq_ok.mp hrest
  obtain ⟨_, _, hfin⟩ := bind_eq_ok.mp hrest
  simp [pure, Except.pure] at hfin
  subst hfin
  unfold insertTXs at hres
  simp only [hheight, htxs, ite_true] at hres
  generalize hsw : sweep accounts ((height + 1) % COUNT_SEGMENTS) (height + 1) = sw at hres
  obtain ⟨swept, rent'⟩ := sw
  have hsweep := effInv_sweep hs hi ((height + 1) % COUNT_SEGMENTS)
  rw [hsw] at hsweep
  have hss : Sorted swept := by
    have : swept = (sweep accounts ((height + 1) % COUNT_SEGMENTS) (height + 1)).1 := by rw [hsw]
    rw [this]; exact sorted_filter _ hs
  simp only at hres hsweep
  obtain ⟨state1, h1, hrest⟩ := bind_eq_ok.mp hres
  obtain ⟨state2, h2, hfin⟩ := bind_eq_ok.mp hrest
  simp [pure, Except.pure] at hfin
  obtain ⟨rfl, rfl⟩ := hfin
  have c1 := insertTX_coinbase_spec (state := (swept, [])) hss h1
  have i1 := effInv_grows c1.1 hsweep c1.2.2
  have c2 := effInv_rest tXs c1.1 i1 h2
  refine ⟨sorted_filter _ c2.1, ?_⟩
  rw [htxs]
  simpa using effInv_finish c2.1 c2.2 state2.2

theorem effects_acceptChainFrom {crypto : Crypto} {iDToken : ByteArray} :
    ∀ (blocks : List Block) (height : Nat) (accounts accounts' : List Account) (effects : List EffectKey),
      Sorted accounts → EffInvNext (height + 1) accounts effects →
      acceptChainFrom crypto iDToken height accounts blocks = .ok accounts' →
      (effects ++ chainEffects crypto blocks).Nodup
  | [], _, _, _, effects, _, hi, _ => by simpa [chainEffects] using hi.2.1
  | block :: blocks, height, accounts, accounts', effects, hs, hi, h => by
    unfold acceptChainFrom at h
    by_cases hh : block.header.height ≠ height + 1
    · simp [hh, bind, Except.bind] at h
    · simp only [ne_eq, Decidable.not_not] at hh
      simp only [hh, ne_eq, not_true_eq_false, ite_false] at h
      obtain ⟨mid, hacc, hrest⟩ := bind_eq_ok.mp h
      unfold acceptBlock at hacc
      obtain ⟨_, hvb, hins⟩ := bind_eq_ok.mp hacc
      have h1 := effInv_insertBlock hs hh hvb hi hins
      have h2 := effects_acceptChainFrom blocks (height + 1) mid accounts' _ h1.1 h1.2 hrest
      simpa [chainEffects, List.append_assoc] using h2

theorem single_effect {crypto : Crypto} {iDToken : ByteArray} {blocks : List Block} {accounts : List Account}
    (h : acceptChain crypto iDToken blocks = .ok accounts) :
    (chainEffects crypto blocks).Nodup := by
  have := effects_acceptChainFrom blocks 0 [] accounts [] (by simp [Sorted])
    (by simp [EffInvNext]) h
  simpa using this

end BTokenModel
