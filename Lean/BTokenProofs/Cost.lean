import BTokenProofs.Finality

namespace BTokenModel

structure Attacker where
  shareAttacker : ℝ
  costSlot : ℝ
  deterrent : ℝ

noncomputable section

def outside (spendAttacker feeHonest : ℝ) : Attacker :=
  { shareAttacker := spendAttacker / (spendAttacker + feeHonest)
    costSlot := spendAttacker
    deterrent := 0 }

def pool (shareHashPool spendAttacker feeHonest incomeFuture : ℝ) : Attacker :=
  { shareAttacker := shareHashPool + (1 - shareHashPool) * (outside spendAttacker feeHonest).shareAttacker
    costSlot := shareHashPool * feeHonest + (1 - shareHashPool) * spendAttacker
    deterrent := incomeFuture }

def occurs (event : StateRace → Prop) (leadStart : ℤ) (slots : List Slot) : Prop :=
  ∃ state ∈ runRace (startRace leadStart) slots, event state

def profitWindow (attacker : Attacker) (valuePayment probabilityAttacker probabilityHonest : ℝ)
    (event : StateRace → Prop) (leadStart : ℤ) (countSlots : ℕ) : ℝ :=
  valuePayment * probabilityEvent probabilityAttacker probabilityHonest countSlots
      (fun slots => occurs event leadStart (List.ofFn slots)) -
    attacker.costSlot * countSlots - attacker.deterrent

def countStay (continueAttack : List Slot → Bool) (past : List Slot) : List Slot → ℕ
  | [] => 0
  | slot :: slots => if continueAttack past then countStay continueAttack (past ++ [slot]) slots + 1 else 0

def succeeds (continueAttack : List Slot → Bool) (event : StateRace → Prop) (leadStart : ℤ)
    (slots : List Slot) : Prop :=
  occurs event leadStart (slots.take (countStay continueAttack [] slots))

open Classical in
def profitAdaptive (attacker : Attacker) (valuePayment probabilityAttacker probabilityHonest : ℝ)
    (event : StateRace → Prop) (leadStart : ℤ) (continueAttack : List Slot → Bool) (countSlots : ℕ) : ℝ :=
  ∑ slots : Fin countSlots → Slot, (∏ index, probabilitySlot probabilityAttacker probabilityHonest (slots index)) *
      ((if succeeds continueAttack event leadStart (List.ofFn slots) then valuePayment else 0) -
        attacker.costSlot * countStay continueAttack [] (List.ofFn slots)) -
    attacker.deterrent

end

variable {probabilityAttacker probabilityHonest : ℝ}

theorem count_le_length (state : StateRace) (slots : List Slot) :
    ∀ stateReached ∈ runRace state slots, stateReached.countHonest + stateReached.countAttacker ≤
      state.countHonest + state.countAttacker + slots.length := by
  induction slots generalizing state with
  | nil => simp [runRace]
  | cons slot slots ih =>
    intro stateReached hReached
    simp only [runRace, List.mem_cons] at hReached
    rcases hReached with rfl | hReached
    · simp
    · have := ih (stepRace state slot) stateReached hReached
      cases slot <;> simp only [stepRace, List.length_cons] at this ⊢ <;> omega

theorem mem_runRace_take (state : StateRace) (slots : List Slot) (count : ℕ) :
    ∀ stateReached ∈ runRace state (slots.take count), stateReached ∈ runRace state slots := by
  induction slots generalizing state count with
  | nil => simp
  | cons slot slots ih =>
    cases count with
    | zero => simp [runRace]
    | succ count =>
      intro stateReached hReached
      simp only [List.take_succ_cons, runRace, List.mem_cons] at hReached ⊢
      exact hReached.imp_right (ih _ _ _)

theorem length_le_of_occurs {event : StateRace → Prop} {countConfirmations : ℕ}
    (hNeeds : ∀ state, event state → countConfirmations ≤ state.countHonest + state.countAttacker)
    {leadStart : ℤ} {slots : List Slot} (hOccurs : occurs event leadStart slots) :
    countConfirmations ≤ slots.length := by
  obtain ⟨state, hState, hEvent⟩ := hOccurs
  have hCount := count_le_length _ _ state hState
  have hEventCount := hNeeds state hEvent
  simp only [startRace] at hCount
  omega

theorem probabilitySlot_nonneg (hAttacker : 0 ≤ probabilityAttacker) (hHonest : 0 ≤ probabilityHonest)
    (hSum : probabilityAttacker + probabilityHonest ≤ 1) (slot : Slot) :
    0 ≤ probabilitySlot probabilityAttacker probabilityHonest slot := by
  cases slot <;> simp only [probabilitySlot] <;> linarith

theorem prod_probabilitySlot_nonneg (hAttacker : 0 ≤ probabilityAttacker) (hHonest : 0 ≤ probabilityHonest)
    (hSum : probabilityAttacker + probabilityHonest ≤ 1) {countSlots : ℕ} (slots : Fin countSlots → Slot) :
    0 ≤ ∏ index, probabilitySlot probabilityAttacker probabilityHonest (slots index) :=
  Finset.prod_nonneg fun index _ => probabilitySlot_nonneg hAttacker hHonest hSum (slots index)

theorem probabilityEvent_mono (hAttacker : 0 ≤ probabilityAttacker) (hHonest : 0 ≤ probabilityHonest)
    (hSum : probabilityAttacker + probabilityHonest ≤ 1) {countSlots : ℕ}
    {event eventWider : (Fin countSlots → Slot) → Prop} (hWider : ∀ slots, event slots → eventWider slots) :
    probabilityEvent probabilityAttacker probabilityHonest countSlots event ≤
      probabilityEvent probabilityAttacker probabilityHonest countSlots eventWider := by
  unfold probabilityEvent
  refine Finset.sum_le_sum fun slots _ => ?_
  split_ifs with hEvent hEventWider hEventWider
  · exact le_rfl
  · exact absurd (hWider slots hEvent) hEventWider
  · exact prod_probabilitySlot_nonneg hAttacker hHonest hSum slots
  · exact le_rfl

theorem probabilityEvent_nonneg (hAttacker : 0 ≤ probabilityAttacker) (hHonest : 0 ≤ probabilityHonest)
    (hSum : probabilityAttacker + probabilityHonest ≤ 1) {countSlots : ℕ} (event : (Fin countSlots → Slot) → Prop) :
    0 ≤ probabilityEvent probabilityAttacker probabilityHonest countSlots event := by
  unfold probabilityEvent
  refine Finset.sum_nonneg fun slots _ => ?_
  split_ifs
  · exact prod_probabilitySlot_nonneg hAttacker hHonest hSum slots
  · exact le_rfl

theorem probabilityEvent_le_one (hAttacker : 0 ≤ probabilityAttacker) (hHonest : 0 ≤ probabilityHonest)
    (hSum : probabilityAttacker + probabilityHonest ≤ 1) {countSlots : ℕ} (event : (Fin countSlots → Slot) → Prop) :
    probabilityEvent probabilityAttacker probabilityHonest countSlots event ≤ 1 := by
  refine (probabilityEvent_mono hAttacker hHonest hSum (eventWider := fun _ => True) fun _ _ => trivial).trans_eq ?_
  unfold probabilityEvent
  simp only [ite_true]
  rw [← Fintype.prod_sum fun _ => probabilitySlot probabilityAttacker probabilityHonest]
  simp [sum_probabilitySlot]

theorem probability_lt_of_share {shareAttacker : ℝ} (hAttacker : 0 < probabilityAttacker)
    (hHonest : 0 ≤ probabilityHonest)
    (hShare : probabilityAttacker = shareAttacker * (probabilityAttacker + probabilityHonest))
    (hHalf : shareAttacker < 1 / 2) : probabilityAttacker < probabilityHonest := by
  nlinarith [mul_lt_mul_of_pos_right hHalf (by linarith : 0 < probabilityAttacker + probabilityHonest)]

theorem factors_share {shareAttacker : ℝ} (hAttacker : 0 < probabilityAttacker) (hHonest : 0 ≤ probabilityHonest)
    (hShare : probabilityAttacker = shareAttacker * (probabilityAttacker + probabilityHonest)) :
    factorReversal probabilityAttacker probabilityHonest = 1 / (2 * shareAttacker) ∧
      factorForged probabilityAttacker probabilityHonest = 2 * (1 - shareAttacker) ∧
      ratioDecay probabilityAttacker probabilityHonest = 4 * shareAttacker * (1 - shareAttacker) := by
  have hTotal : 0 < probabilityAttacker + probabilityHonest := by linarith
  have hValue : shareAttacker = probabilityAttacker / (probabilityAttacker + probabilityHonest) := by
    rw [eq_div_iff hTotal.ne']
    exact hShare.symm
  rw [hValue]
  unfold factorReversal factorForged ratioDecay
  refine ⟨?_, ?_, ?_⟩ <;> field_simp <;> ring

theorem attack_unprofitable_of_bound (attacker : Attacker) {valuePayment bound : ℝ} {event : StateRace → Prop}
    {leadStart : ℤ} {countConfirmations : ℕ} (hValue : 0 ≤ valuePayment) (hCost : 0 ≤ attacker.costSlot)
    (hDeterrent : 0 ≤ attacker.deterrent)
    (hBound : ∀ countSlots, probabilityEvent probabilityAttacker probabilityHonest countSlots
      (fun slots => occurs event leadStart (List.ofFn slots)) ≤ bound)
    (hNeeds : ∀ state, event state → countConfirmations ≤ state.countHonest + state.countAttacker)
    (hCheap : valuePayment * bound ≤ attacker.costSlot * countConfirmations + attacker.deterrent)
    (countSlots : ℕ) :
    profitWindow attacker valuePayment probabilityAttacker probabilityHonest event leadStart countSlots ≤ 0 := by
  unfold profitWindow
  have hSpent : 0 ≤ attacker.costSlot * (countSlots : ℝ) := mul_nonneg hCost (Nat.cast_nonneg _)
  rcases lt_or_ge countSlots countConfirmations with hShort | hLong
  · have hZero : probabilityEvent probabilityAttacker probabilityHonest countSlots
        (fun slots => occurs event leadStart (List.ofFn slots)) = 0 := by
      unfold probabilityEvent
      refine Finset.sum_eq_zero fun slots _ => ite_eq_right fun hOccurs => ?_
      have hLength := length_le_of_occurs hNeeds hOccurs
      rw [List.length_ofFn] at hLength
      omega
    rw [hZero]
    linarith
  · have hGain := mul_le_mul_of_nonneg_left (hBound countSlots) hValue
    have hSpentMore : attacker.costSlot * (countConfirmations : ℝ) ≤ attacker.costSlot * countSlots :=
      mul_le_mul_of_nonneg_left (by exact_mod_cast hLong) hCost
    linarith

theorem attack_unprofitable_reversal (attacker : Attacker) {valuePayment : ℝ} (hAttacker : 0 < probabilityAttacker)
    (hHonest : 0 ≤ probabilityHonest) (hSum : probabilityAttacker + probabilityHonest ≤ 1)
    (hShare : probabilityAttacker = attacker.shareAttacker * (probabilityAttacker + probabilityHonest))
    (hHalf : attacker.shareAttacker < 1 / 2) (hValue : 0 ≤ valuePayment) (hCost : 0 ≤ attacker.costSlot)
    (hDeterrent : 0 ≤ attacker.deterrent) (leadStart : ℤ) (countConfirmations : ℕ)
    (hCheap : valuePayment * (factorReversal probabilityAttacker probabilityHonest ^ leadStart *
        ratioDecay probabilityAttacker probabilityHonest ^ countConfirmations) ≤
      attacker.costSlot * countConfirmations + attacker.deterrent)
    (countSlots : ℕ) :
    profitWindow attacker valuePayment probabilityAttacker probabilityHonest (isReversal countConfirmations)
      leadStart countSlots ≤ 0 :=
  attack_unprofitable_of_bound attacker hValue hCost hDeterrent
    (probability_reversal_le hAttacker (probability_lt_of_share hAttacker hHonest hShare hHalf) hSum leadStart
      countConfirmations)
    (fun _ hState => hState.1.trans (Nat.le_add_right _ _)) hCheap countSlots

theorem attack_unprofitable_forged (attacker : Attacker) {valuePayment : ℝ} (hAttacker : 0 < probabilityAttacker)
    (hHonest : 0 ≤ probabilityHonest) (hSum : probabilityAttacker + probabilityHonest ≤ 1)
    (hShare : probabilityAttacker = attacker.shareAttacker * (probabilityAttacker + probabilityHonest))
    (hHalf : attacker.shareAttacker < 1 / 2) (hValue : 0 ≤ valuePayment) (hCost : 0 ≤ attacker.costSlot)
    (hDeterrent : 0 ≤ attacker.deterrent) (leadStart : ℤ) (countConfirmations : ℕ)
    (hCheap : valuePayment * (factorForged probabilityAttacker probabilityHonest ^ leadStart *
        ratioDecay probabilityAttacker probabilityHonest ^ countConfirmations) ≤
      attacker.costSlot * countConfirmations + attacker.deterrent)
    (countSlots : ℕ) :
    profitWindow attacker valuePayment probabilityAttacker probabilityHonest (isForged countConfirmations)
      leadStart countSlots ≤ 0 :=
  attack_unprofitable_of_bound attacker hValue hCost hDeterrent
    (probability_forged_le hAttacker (probability_lt_of_share hAttacker hHonest hShare hHalf) hSum leadStart
      countConfirmations)
    (fun _ hState => hState.1.trans (Nat.le_add_left _ _)) hCheap countSlots

theorem attack_unprofitable_majority (attacker : Attacker) {valuePayment : ℝ} {event : StateRace → Prop}
    {countConfirmations : ℕ} (hAttacker : 0 ≤ probabilityAttacker) (hHonest : 0 ≤ probabilityHonest)
    (hSum : probabilityAttacker + probabilityHonest ≤ 1) (hValue : 0 ≤ valuePayment)
    (hCost : 0 ≤ attacker.costSlot) (hDeterrent : 0 ≤ attacker.deterrent)
    (hNeeds : ∀ state, event state → countConfirmations ≤ state.countHonest + state.countAttacker)
    (hCheap : valuePayment ≤ attacker.costSlot * countConfirmations + attacker.deterrent)
    (leadStart : ℤ) (countSlots : ℕ) :
    profitWindow attacker valuePayment probabilityAttacker probabilityHonest event leadStart countSlots ≤ 0 :=
  attack_unprofitable_of_bound attacker hValue hCost hDeterrent
    (fun _ => probabilityEvent_le_one hAttacker hHonest hSum _) hNeeds (by rwa [mul_one]) countSlots

theorem confirmations_exist (attacker : Attacker) {valuePayment : ℝ} (hAttacker : 0 ≤ probabilityAttacker)
    (hHonest : 0 ≤ probabilityHonest) (hSum : probabilityAttacker + probabilityHonest ≤ 1)
    (hValue : 0 ≤ valuePayment) (hCost : 0 < attacker.costSlot) (hDeterrent : 0 ≤ attacker.deterrent)
    (event : ℕ → StateRace → Prop)
    (hNeeds : ∀ countConfirmations state, event countConfirmations state →
      countConfirmations ≤ state.countHonest + state.countAttacker) :
    ∃ countMinimum : ℕ, ∀ countConfirmations, countMinimum ≤ countConfirmations → ∀ leadStart countSlots,
      profitWindow attacker valuePayment probabilityAttacker probabilityHonest (event countConfirmations)
        leadStart countSlots ≤ 0 := by
  refine ⟨⌈valuePayment / attacker.costSlot⌉₊, fun countConfirmations hEnough leadStart countSlots =>
    attack_unprofitable_majority attacker hAttacker hHonest hSum hValue hCost.le hDeterrent
      (hNeeds countConfirmations) ?_ leadStart countSlots⟩
  have hRatio : valuePayment / attacker.costSlot ≤ countConfirmations :=
    (Nat.le_ceil _).trans (by exact_mod_cast hEnough)
  rw [div_le_iff₀ hCost] at hRatio
  linarith

theorem outside_unprofitable {spendAttacker feeHonest valuePayment : ℝ} (hFee : 0 < feeHonest)
    (hSpend : 0 ≤ spendAttacker) (hValue : 0 ≤ valuePayment) (hAttacker : 0 < probabilityAttacker)
    (hHonest : 0 ≤ probabilityHonest) (hSum : probabilityAttacker + probabilityHonest ≤ 1)
    (hShare : probabilityAttacker =
      spendAttacker / (spendAttacker + feeHonest) * (probabilityAttacker + probabilityHonest))
    (leadStart : ℤ) (countConfirmations : ℕ) :
    (spendAttacker < feeHonest →
      valuePayment * (factorReversal probabilityAttacker probabilityHonest ^ leadStart *
        ratioDecay probabilityAttacker probabilityHonest ^ countConfirmations) ≤ spendAttacker * countConfirmations →
      ∀ countSlots, profitWindow (outside spendAttacker feeHonest) valuePayment probabilityAttacker
        probabilityHonest (isReversal countConfirmations) leadStart countSlots ≤ 0) ∧
    (spendAttacker < feeHonest →
      valuePayment * (factorForged probabilityAttacker probabilityHonest ^ leadStart *
        ratioDecay probabilityAttacker probabilityHonest ^ countConfirmations) ≤ spendAttacker * countConfirmations →
      ∀ countSlots, profitWindow (outside spendAttacker feeHonest) valuePayment probabilityAttacker
        probabilityHonest (isForged countConfirmations) leadStart countSlots ≤ 0) ∧
    (feeHonest ≤ spendAttacker → valuePayment / feeHonest ≤ countConfirmations →
      ∀ event : StateRace → Prop,
        (∀ state, event state → countConfirmations ≤ state.countHonest + state.countAttacker) →
      ∀ countSlots, profitWindow (outside spendAttacker feeHonest) valuePayment probabilityAttacker
        probabilityHonest event leadStart countSlots ≤ 0) := by
  have hHalf : spendAttacker < feeHonest → (outside spendAttacker feeHonest).shareAttacker < 1 / 2 := by
    intro hLess
    show spendAttacker / (spendAttacker + feeHonest) < 1 / 2
    rw [div_lt_iff₀ (by linarith)]
    linarith
  have hDeterrent : 0 ≤ (outside spendAttacker feeHonest).deterrent := le_rfl
  refine ⟨fun hLess hCheap => attack_unprofitable_reversal _ hAttacker hHonest hSum hShare (hHalf hLess) hValue
      hSpend hDeterrent leadStart countConfirmations (by simp only [outside]; linarith),
    fun hLess hCheap => attack_unprofitable_forged _ hAttacker hHonest hSum hShare (hHalf hLess) hValue
      hSpend hDeterrent leadStart countConfirmations (by simp only [outside]; linarith),
    fun hMore hEnough event hNeeds => attack_unprofitable_majority _ hAttacker.le hHonest hSum hValue hSpend
      hDeterrent hNeeds ?_ leadStart⟩
  rw [div_le_iff₀ hFee] at hEnough
  have hSpendMore := mul_le_mul_of_nonneg_left hMore (Nat.cast_nonneg countConfirmations : (0 : ℝ) ≤ _)
  simp only [outside]
  linarith

theorem pool_unprofitable {shareHashPool spendAttacker feeHonest incomeFuture valuePayment : ℝ}
    (hPoolNonneg : 0 ≤ shareHashPool) (hPoolLeOne : shareHashPool ≤ 1) (hFee : 0 ≤ feeHonest)
    (hSpend : 0 ≤ spendAttacker) (hIncome : 0 ≤ incomeFuture) (hValue : 0 ≤ valuePayment)
    (hAttacker : 0 < probabilityAttacker) (hHonest : 0 ≤ probabilityHonest)
    (hSum : probabilityAttacker + probabilityHonest ≤ 1)
    (hShare : probabilityAttacker = (shareHashPool + (1 - shareHashPool) *
      (spendAttacker / (spendAttacker + feeHonest))) * (probabilityAttacker + probabilityHonest))
    (leadStart : ℤ) (countConfirmations : ℕ) :
    (shareHashPool + (1 - shareHashPool) * (spendAttacker / (spendAttacker + feeHonest)) < 1 / 2 →
      valuePayment * (factorReversal probabilityAttacker probabilityHonest ^ leadStart *
        ratioDecay probabilityAttacker probabilityHonest ^ countConfirmations) ≤
        (shareHashPool * feeHonest + (1 - shareHashPool) * spendAttacker) * countConfirmations + incomeFuture →
      ∀ countSlots, profitWindow (pool shareHashPool spendAttacker feeHonest incomeFuture) valuePayment
        probabilityAttacker probabilityHonest (isReversal countConfirmations) leadStart countSlots ≤ 0) ∧
    (shareHashPool + (1 - shareHashPool) * (spendAttacker / (spendAttacker + feeHonest)) < 1 / 2 →
      valuePayment * (factorForged probabilityAttacker probabilityHonest ^ leadStart *
        ratioDecay probabilityAttacker probabilityHonest ^ countConfirmations) ≤
        (shareHashPool * feeHonest + (1 - shareHashPool) * spendAttacker) * countConfirmations + incomeFuture →
      ∀ countSlots, profitWindow (pool shareHashPool spendAttacker feeHonest incomeFuture) valuePayment
        probabilityAttacker probabilityHonest (isForged countConfirmations) leadStart countSlots ≤ 0) ∧
    (valuePayment ≤
        (shareHashPool * feeHonest + (1 - shareHashPool) * spendAttacker) * countConfirmations + incomeFuture →
      ∀ event : StateRace → Prop,
        (∀ state, event state → countConfirmations ≤ state.countHonest + state.countAttacker) →
      ∀ countSlots, profitWindow (pool shareHashPool spendAttacker feeHonest incomeFuture) valuePayment
        probabilityAttacker probabilityHonest event leadStart countSlots ≤ 0) := by
  have hCost : 0 ≤ (pool shareHashPool spendAttacker feeHonest incomeFuture).costSlot :=
    add_nonneg (mul_nonneg hPoolNonneg hFee) (mul_nonneg (by linarith) hSpend)
  exact ⟨fun hHalf hCheap => attack_unprofitable_reversal _ hAttacker hHonest hSum hShare hHalf hValue hCost
      hIncome leadStart countConfirmations hCheap,
    fun hHalf hCheap => attack_unprofitable_forged _ hAttacker hHonest hSum hShare hHalf hValue hCost
      hIncome leadStart countConfirmations hCheap,
    fun hCheap event hNeeds => attack_unprofitable_majority _ hAttacker.le hHonest hSum hValue hCost hIncome
      hNeeds hCheap leadStart⟩

theorem attack_adaptive_le (attacker : Attacker) {valuePayment : ℝ} {event : StateRace → Prop}
    {countConfirmations : ℕ} (hAttacker : 0 ≤ probabilityAttacker) (hHonest : 0 ≤ probabilityHonest)
    (hSum : probabilityAttacker + probabilityHonest ≤ 1) (hCost : 0 ≤ attacker.costSlot)
    (hNeeds : ∀ state, event state → countConfirmations ≤ state.countHonest + state.countAttacker)
    (leadStart : ℤ) (continueAttack : List Slot → Bool) (countSlots : ℕ) :
    profitAdaptive attacker valuePayment probabilityAttacker probabilityHonest event leadStart continueAttack
        countSlots ≤
      (valuePayment - attacker.costSlot * countConfirmations) *
        probabilityEvent probabilityAttacker probabilityHonest countSlots
          (fun slots => succeeds continueAttack event leadStart (List.ofFn slots)) -
        attacker.deterrent := by
  unfold profitAdaptive probabilityEvent
  rw [Finset.mul_sum]
  refine sub_le_sub_right (Finset.sum_le_sum fun slots _ => ?_) _
  have hProduct := prod_probabilitySlot_nonneg hAttacker hHonest hSum slots
  have hStay : 0 ≤ attacker.costSlot * (countStay continueAttack [] (List.ofFn slots) : ℝ) :=
    mul_nonneg hCost (Nat.cast_nonneg _)
  split_ifs with hSucceeds
  · have hLong : countConfirmations ≤ countStay continueAttack [] (List.ofFn slots) :=
      (length_le_of_occurs hNeeds hSucceeds).trans (List.length_take_le _ _)
    have hSpentMore : attacker.costSlot * (countConfirmations : ℝ) ≤
        attacker.costSlot * countStay continueAttack [] (List.ofFn slots) :=
      mul_le_mul_of_nonneg_left (by exact_mod_cast hLong) hCost
    nlinarith [mul_nonneg hProduct (sub_nonneg.mpr hSpentMore)]
  · nlinarith [mul_nonneg hProduct hStay]

theorem probability_success_le (hAttacker : 0 ≤ probabilityAttacker) (hHonest : 0 ≤ probabilityHonest)
    (hSum : probabilityAttacker + probabilityHonest ≤ 1) (event : StateRace → Prop) (leadStart : ℤ)
    (continueAttack : List Slot → Bool) (countSlots : ℕ) :
    probabilityEvent probabilityAttacker probabilityHonest countSlots
        (fun slots => succeeds continueAttack event leadStart (List.ofFn slots)) ≤
      probabilityEvent probabilityAttacker probabilityHonest countSlots
        (fun slots => occurs event leadStart (List.ofFn slots)) :=
  probabilityEvent_mono hAttacker hHonest hSum fun _ ⟨state, hState, hEvent⟩ =>
    ⟨state, mem_runRace_take _ _ _ state hState, hEvent⟩

theorem adaptive_unprofitable (attacker : Attacker) {valuePayment : ℝ} {event : StateRace → Prop}
    {countConfirmations : ℕ} (hAttacker : 0 ≤ probabilityAttacker) (hHonest : 0 ≤ probabilityHonest)
    (hSum : probabilityAttacker + probabilityHonest ≤ 1) (hCost : 0 ≤ attacker.costSlot)
    (hDeterrent : 0 ≤ attacker.deterrent)
    (hNeeds : ∀ state, event state → countConfirmations ≤ state.countHonest + state.countAttacker)
    (hCheap : valuePayment ≤ attacker.costSlot * countConfirmations + attacker.deterrent)
    (leadStart : ℤ) (continueAttack : List Slot → Bool) (countSlots : ℕ) :
    profitAdaptive attacker valuePayment probabilityAttacker probabilityHonest event leadStart continueAttack
      countSlots ≤ 0 := by
  have hProfit := attack_adaptive_le attacker (valuePayment := valuePayment) hAttacker hHonest hSum hCost hNeeds
    leadStart continueAttack countSlots
  have hNonneg := probabilityEvent_nonneg hAttacker hHonest hSum
    (fun slots : Fin countSlots → Slot => succeeds continueAttack event leadStart (List.ofFn slots))
  have hLeOne := probabilityEvent_le_one hAttacker hHonest hSum
    (fun slots : Fin countSlots → Slot => succeeds continueAttack event leadStart (List.ofFn slots))
  rcases le_total (valuePayment - attacker.costSlot * countConfirmations) 0 with hGain | hGain
  · nlinarith [mul_nonpos_of_nonpos_of_nonneg hGain hNonneg]
  · nlinarith [mul_le_mul_of_nonneg_left hLeOne hGain]

theorem adaptive_profit_le_of_bound (attacker : Attacker) {valuePayment bound : ℝ} {event : StateRace → Prop}
    {countConfirmations : ℕ} (hAttacker : 0 ≤ probabilityAttacker) (hHonest : 0 ≤ probabilityHonest)
    (hSum : probabilityAttacker + probabilityHonest ≤ 1) (hCost : 0 ≤ attacker.costSlot)
    (hNeeds : ∀ state, event state → countConfirmations ≤ state.countHonest + state.countAttacker)
    (hPays : attacker.costSlot * countConfirmations ≤ valuePayment) (leadStart : ℤ)
    (continueAttack : List Slot → Bool) (countSlots : ℕ)
    (hBound : probabilityEvent probabilityAttacker probabilityHonest countSlots
      (fun slots => occurs event leadStart (List.ofFn slots)) ≤ bound) :
    profitAdaptive attacker valuePayment probabilityAttacker probabilityHonest event leadStart continueAttack
        countSlots ≤
      (valuePayment - attacker.costSlot * countConfirmations) * bound - attacker.deterrent := by
  have hProfit := attack_adaptive_le attacker (valuePayment := valuePayment) hAttacker hHonest hSum hCost hNeeds
    leadStart continueAttack countSlots
  have hSuccess := probability_success_le hAttacker hHonest hSum event leadStart continueAttack countSlots
  nlinarith [mul_le_mul_of_nonneg_left (hSuccess.trans hBound) (sub_nonneg.mpr hPays)]

theorem adaptive_profit_le_reversal (attacker : Attacker) {valuePayment : ℝ}
    (hAttacker : 0 < probabilityAttacker) (hHonest : 0 ≤ probabilityHonest)
    (hSum : probabilityAttacker + probabilityHonest ≤ 1)
    (hShare : probabilityAttacker = attacker.shareAttacker * (probabilityAttacker + probabilityHonest))
    (hHalf : attacker.shareAttacker < 1 / 2) (hCost : 0 ≤ attacker.costSlot) (countConfirmations : ℕ)
    (hPays : attacker.costSlot * countConfirmations ≤ valuePayment) (leadStart : ℤ)
    (continueAttack : List Slot → Bool) (countSlots : ℕ) :
    profitAdaptive attacker valuePayment probabilityAttacker probabilityHonest (isReversal countConfirmations)
        leadStart continueAttack countSlots ≤
      (valuePayment - attacker.costSlot * countConfirmations) *
        (factorReversal probabilityAttacker probabilityHonest ^ leadStart *
          ratioDecay probabilityAttacker probabilityHonest ^ countConfirmations) - attacker.deterrent :=
  adaptive_profit_le_of_bound attacker hAttacker.le hHonest hSum hCost
    (fun _ hState => hState.1.trans (Nat.le_add_right _ _)) hPays leadStart continueAttack countSlots
    (probability_reversal_le hAttacker (probability_lt_of_share hAttacker hHonest hShare hHalf) hSum leadStart
      countConfirmations countSlots)

theorem adaptive_profit_le_forged (attacker : Attacker) {valuePayment : ℝ}
    (hAttacker : 0 < probabilityAttacker) (hHonest : 0 ≤ probabilityHonest)
    (hSum : probabilityAttacker + probabilityHonest ≤ 1)
    (hShare : probabilityAttacker = attacker.shareAttacker * (probabilityAttacker + probabilityHonest))
    (hHalf : attacker.shareAttacker < 1 / 2) (hCost : 0 ≤ attacker.costSlot) (countConfirmations : ℕ)
    (hPays : attacker.costSlot * countConfirmations ≤ valuePayment) (leadStart : ℤ)
    (continueAttack : List Slot → Bool) (countSlots : ℕ) :
    profitAdaptive attacker valuePayment probabilityAttacker probabilityHonest (isForged countConfirmations)
        leadStart continueAttack countSlots ≤
      (valuePayment - attacker.costSlot * countConfirmations) *
        (factorForged probabilityAttacker probabilityHonest ^ leadStart *
          ratioDecay probabilityAttacker probabilityHonest ^ countConfirmations) - attacker.deterrent :=
  adaptive_profit_le_of_bound attacker hAttacker.le hHonest hSum hCost
    (fun _ hState => hState.1.trans (Nat.le_add_left _ _)) hPays leadStart continueAttack countSlots
    (probability_forged_le hAttacker (probability_lt_of_share hAttacker hHonest hShare hHalf) hSum leadStart
      countConfirmations countSlots)

end BTokenModel
