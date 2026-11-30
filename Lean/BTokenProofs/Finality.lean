import Mathlib
import BTokenModel.Race

namespace BTokenModel

instance : Fintype Slot where
  elems := {.attacker, .honest, .wasted}
  complete := by
    intro slot
    cases slot <;> simp

noncomputable section

def probabilitySlot (probabilityAttacker probabilityHonest : ℝ) : Slot → ℝ
  | .attacker => probabilityAttacker
  | .honest => probabilityHonest
  | .wasted => 1 - probabilityAttacker - probabilityHonest

open Classical in
def probabilityEvent (probabilityAttacker probabilityHonest : ℝ) (countSlots : ℕ)
    (event : (Fin countSlots → Slot) → Prop) : ℝ :=
  ∑ slots : Fin countSlots → Slot,
    if event slots then ∏ index, probabilitySlot probabilityAttacker probabilityHonest (slots index) else 0

def factorReversal (probabilityAttacker probabilityHonest : ℝ) : ℝ :=
  (probabilityHonest + probabilityAttacker) / (2 * probabilityAttacker)

def factorForged (probabilityAttacker probabilityHonest : ℝ) : ℝ :=
  2 * probabilityHonest / (probabilityHonest + probabilityAttacker)

def ratioDecay (probabilityAttacker probabilityHonest : ℝ) : ℝ :=
  4 * probabilityHonest * probabilityAttacker / (probabilityHonest + probabilityAttacker) ^ 2

end

variable {probabilityAttacker probabilityHonest : ℝ}

theorem sum_slot (f : Slot → ℝ) : ∑ slot, f slot = f .attacker + f .honest + f .wasted := by
  show ∑ slot ∈ {Slot.attacker, Slot.honest, Slot.wasted}, f slot = _
  simp [add_assoc]

theorem sum_probabilitySlot :
    ∑ slot, probabilitySlot probabilityAttacker probabilityHonest slot = 1 := by
  rw [sum_slot]
  simp only [probabilitySlot]
  ring

theorem sum_slots_cons {countSlots : ℕ} (f : (Fin (countSlots + 1) → Slot) → ℝ) :
    ∑ slots, f slots = ∑ slot, ∑ slots : Fin countSlots → Slot, f (Fin.cons slot slots) := by
  rw [← (Fin.consEquiv fun _ => Slot).sum_comp, Fintype.sum_prod_type]
  rfl

theorem probability_reach_le (hAttacker : 0 ≤ probabilityAttacker) (hHonest : 0 ≤ probabilityHonest)
    (hSum : probabilityAttacker + probabilityHonest ≤ 1)
    (target : StateRace → Prop) (potential : StateRace → ℝ)
    (hNonneg : ∀ state, 0 ≤ potential state)
    (hTarget : ∀ state, target state → 1 ≤ potential state)
    (hStep : ∀ state, ¬target state →
      ∑ slot, probabilitySlot probabilityAttacker probabilityHonest slot * potential (stepRace state slot) ≤
        potential state)
    (countSlots : ℕ) (state : StateRace) :
    probabilityEvent probabilityAttacker probabilityHonest countSlots
        (fun slots => ∃ stateReached ∈ runRace state (List.ofFn slots), target stateReached) ≤
      potential state := by
  classical
  induction countSlots generalizing state with
  | zero =>
    unfold probabilityEvent
    rw [Fintype.sum_unique]
    simp only [List.ofFn_zero, runRace, List.mem_singleton, exists_eq_left, Finset.univ_eq_empty,
      Finset.prod_empty]
    split_ifs with hReached
    · exact hTarget state hReached
    · exact hNonneg state
  | succ countSlots ih =>
    unfold probabilityEvent
    rw [sum_slots_cons]
    simp only [List.ofFn_cons, runRace, List.mem_cons, exists_eq_or_imp, Fin.prod_univ_succ, Fin.cons_zero,
      Fin.cons_succ]
    by_cases hReached : target state
    · have hMass : ∑ slots : Fin countSlots → Slot,
          ∏ index, probabilitySlot probabilityAttacker probabilityHonest (slots index) = 1 := by
        rw [← Fintype.prod_sum fun _ => probabilitySlot probabilityAttacker probabilityHonest]
        simp [sum_probabilitySlot]
      simp only [hReached, true_or, ite_true, ← Finset.mul_sum, hMass, mul_one, sum_probabilitySlot]
      exact hTarget state hReached
    · simp only [hReached, false_or]
      calc _ = ∑ slot, probabilitySlot probabilityAttacker probabilityHonest slot *
              probabilityEvent probabilityAttacker probabilityHonest countSlots
                (fun slots => ∃ stateReached ∈ runRace (stepRace state slot) (List.ofFn slots),
                  target stateReached) := by
            unfold probabilityEvent
            refine Finset.sum_congr rfl fun slot _ => ?_
            rw [Finset.mul_sum]
            refine Finset.sum_congr rfl fun slots _ => ?_
            split_ifs <;> simp
        _ ≤ ∑ slot, probabilitySlot probabilityAttacker probabilityHonest slot * potential (stepRace state slot) :=
            Finset.sum_le_sum fun slot _ => mul_le_mul_of_nonneg_left (ih _)
              (by cases slot <;> simp only [probabilitySlot] <;> linarith)
        _ ≤ potential state := hStep state hReached

theorem ratioDecay_pos (hAttacker : 0 < probabilityAttacker) (hHonest : probabilityAttacker < probabilityHonest) :
    0 < ratioDecay probabilityAttacker probabilityHonest := by
  have : 0 < probabilityHonest := by linarith
  unfold ratioDecay
  positivity

theorem probability_reach_count_le (hAttacker : 0 < probabilityAttacker)
    (hHonest : probabilityAttacker < probabilityHonest) (hSum : probabilityAttacker + probabilityHonest ≤ 1)
    {factor : ℝ} (hFactor : 1 ≤ factor) (count : StateRace → ℕ) (countConfirmations : ℕ) (leadStart : ℤ)
    (hStart : count (startRace leadStart) = 0)
    (hStep : ∀ state, ∑ slot, probabilitySlot probabilityAttacker probabilityHonest slot *
        (factor ^ (stepRace state slot).lead * (ratioDecay probabilityAttacker probabilityHonest)⁻¹ ^
          ((count (stepRace state slot) : ℤ) - countConfirmations)) =
      factor ^ state.lead * (ratioDecay probabilityAttacker probabilityHonest)⁻¹ ^
        ((count state : ℤ) - countConfirmations))
    (countSlots : ℕ) :
    probabilityEvent probabilityAttacker probabilityHonest countSlots
        (fun slots => ∃ state ∈ runRace (startRace leadStart) (List.ofFn slots),
          countConfirmations ≤ count state ∧ 0 ≤ state.lead) ≤
      factor ^ leadStart * ratioDecay probabilityAttacker probabilityHonest ^ countConfirmations := by
  have hDecay := ratioDecay_pos hAttacker hHonest
  have hInverse : 1 ≤ (ratioDecay probabilityAttacker probabilityHonest)⁻¹ := by
    rw [one_le_inv₀ hDecay, ratioDecay, div_le_one (by nlinarith)]
    nlinarith [sq_nonneg (probabilityHonest - probabilityAttacker)]
  refine (probability_reach_le hAttacker.le (by linarith) hSum _
    (fun state => factor ^ state.lead * (ratioDecay probabilityAttacker probabilityHonest)⁻¹ ^
      ((count state : ℤ) - countConfirmations))
    (fun state => ?_) (fun state hReached => ?_) (fun state _ => (hStep state).le) countSlots
    (startRace leadStart)).trans_eq ?_
  · exact mul_nonneg (zpow_pos (by linarith) _).le (zpow_pos (by linarith) _).le
  · exact one_le_mul_of_one_le_of_one_le (one_le_zpow₀ hFactor hReached.2)
      (one_le_zpow₀ hInverse (by have := hReached.1; omega))
  · rw [hStart]
    simp only [startRace, Nat.cast_zero, zero_sub, zpow_neg, zpow_natCast, inv_pow, inv_inv]

theorem probability_reversal_le (hAttacker : 0 < probabilityAttacker)
    (hHonest : probabilityAttacker < probabilityHonest) (hSum : probabilityAttacker + probabilityHonest ≤ 1)
    (leadStart : ℤ) (countConfirmations countSlots : ℕ) :
    probabilityEvent probabilityAttacker probabilityHonest countSlots
        (fun slots => ∃ state ∈ runRace (startRace leadStart) (List.ofFn slots),
          isReversal countConfirmations state) ≤
      factorReversal probabilityAttacker probabilityHonest ^ leadStart *
        ratioDecay probabilityAttacker probabilityHonest ^ countConfirmations := by
  have hFactor : 1 ≤ factorReversal probabilityAttacker probabilityHonest := by
    rw [factorReversal, le_div_iff₀ (by linarith)]
    linarith
  have hKey : probabilityAttacker * factorReversal probabilityAttacker probabilityHonest +
      probabilityHonest * (factorReversal probabilityAttacker probabilityHonest)⁻¹ *
        (ratioDecay probabilityAttacker probabilityHonest)⁻¹ = probabilityAttacker + probabilityHonest := by
    unfold factorReversal ratioDecay
    have : 0 < probabilityHonest := by linarith
    field_simp
    ring
  refine probability_reach_count_le hAttacker hHonest hSum hFactor StateRace.countHonest countConfirmations
    leadStart rfl (fun state => ?_) countSlots
  rw [sum_slot]
  simp only [probabilitySlot, stepRace]
  push_cast
  rw [show (state.countHonest : ℤ) + 1 - countConfirmations = state.countHonest - countConfirmations + 1 by ring,
    zpow_add_one₀ (by linarith : (0 : ℝ) < _).ne', zpow_sub_one₀ (by linarith : (0 : ℝ) < _).ne',
    zpow_add_one₀ (inv_pos.mpr (ratioDecay_pos hAttacker hHonest)).ne']
  linear_combination (factorReversal probabilityAttacker probabilityHonest ^ state.lead *
    (ratioDecay probabilityAttacker probabilityHonest)⁻¹ ^ ((state.countHonest : ℤ) - countConfirmations)) * hKey

theorem probability_forged_le (hAttacker : 0 < probabilityAttacker)
    (hHonest : probabilityAttacker < probabilityHonest) (hSum : probabilityAttacker + probabilityHonest ≤ 1)
    (leadStart : ℤ) (countConfirmations countSlots : ℕ) :
    probabilityEvent probabilityAttacker probabilityHonest countSlots
        (fun slots => ∃ state ∈ runRace (startRace leadStart) (List.ofFn slots),
          isForged countConfirmations state) ≤
      factorForged probabilityAttacker probabilityHonest ^ leadStart *
        ratioDecay probabilityAttacker probabilityHonest ^ countConfirmations := by
  have hFactor : 1 ≤ factorForged probabilityAttacker probabilityHonest := by
    rw [factorForged, le_div_iff₀ (by linarith)]
    linarith
  have hKey : probabilityAttacker * factorForged probabilityAttacker probabilityHonest *
        (ratioDecay probabilityAttacker probabilityHonest)⁻¹ +
      probabilityHonest * (factorForged probabilityAttacker probabilityHonest)⁻¹ =
        probabilityAttacker + probabilityHonest := by
    unfold factorForged ratioDecay
    have : 0 < probabilityHonest := by linarith
    field_simp
    ring
  refine probability_reach_count_le hAttacker hHonest hSum hFactor StateRace.countAttacker countConfirmations
    leadStart rfl (fun state => ?_) countSlots
  rw [sum_slot]
  simp only [probabilitySlot, stepRace]
  push_cast
  rw [show (state.countAttacker : ℤ) + 1 - countConfirmations = state.countAttacker - countConfirmations + 1 by
      ring,
    zpow_add_one₀ (by linarith : (0 : ℝ) < _).ne', zpow_sub_one₀ (by linarith : (0 : ℝ) < _).ne',
    zpow_add_one₀ (inv_pos.mpr (ratioDecay_pos hAttacker hHonest)).ne']
  linear_combination (factorForged probabilityAttacker probabilityHonest ^ state.lead *
    (ratioDecay probabilityAttacker probabilityHonest)⁻¹ ^ ((state.countAttacker : ℤ) - countConfirmations)) * hKey

end BTokenModel
