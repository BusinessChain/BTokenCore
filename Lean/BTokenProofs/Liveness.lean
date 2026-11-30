import BTokenProofs.Finality

namespace BTokenModel

noncomputable section

def factorStall (probabilityAttacker probabilityHonest : ℝ) : ℝ :=
  Real.sqrt (probabilityHonest / probabilityAttacker)

def ratioStall (probabilityAttacker probabilityHonest : ℝ) : ℝ :=
  1 - (Real.sqrt probabilityHonest - Real.sqrt probabilityAttacker) ^ 2

end

variable {probabilityAttacker probabilityHonest : ℝ}

theorem sum_potential_stall (hAttacker : 0 < probabilityAttacker)
    (hHonest : probabilityAttacker < probabilityHonest) (countSlots : ℕ) (state : StateRace) :
    ∑ slots : Fin countSlots → Slot,
        (∏ index, probabilitySlot probabilityAttacker probabilityHonest (slots index)) *
          factorStall probabilityAttacker probabilityHonest ^ (List.foldl stepRace state (List.ofFn slots)).lead =
      factorStall probabilityAttacker probabilityHonest ^ state.lead *
        ratioStall probabilityAttacker probabilityHonest ^ countSlots := by
  have hPositive : 0 < probabilityHonest := by linarith
  have hFactor : 0 < factorStall probabilityAttacker probabilityHonest :=
    Real.sqrt_pos.mpr (div_pos hPositive hAttacker)
  have hKey : probabilityAttacker * factorStall probabilityAttacker probabilityHonest +
      probabilityHonest * (factorStall probabilityAttacker probabilityHonest)⁻¹ +
        (1 - probabilityAttacker - probabilityHonest) = ratioStall probabilityAttacker probabilityHonest := by
    have hRootAttacker := Real.sqrt_pos.mpr hAttacker
    have hRootHonest := Real.sqrt_pos.mpr hPositive
    have hSquareAttacker := Real.sq_sqrt hAttacker.le
    have hSquareHonest := Real.sq_sqrt hPositive.le
    unfold factorStall ratioStall
    rw [Real.sqrt_div' _ hAttacker.le]
    field_simp
    nlinarith [hSquareAttacker, hSquareHonest]
  induction countSlots generalizing state with
  | zero => simp
  | succ countSlots ih =>
    rw [sum_slots_cons]
    simp only [List.ofFn_cons, List.foldl_cons, Fin.prod_univ_succ, Fin.cons_zero, Fin.cons_succ, mul_assoc,
      ← Finset.mul_sum, ih]
    rw [sum_slot]
    simp only [probabilitySlot, stepRace]
    rw [zpow_add_one₀ hFactor.ne', zpow_sub_one₀ hFactor.ne', pow_succ, ← hKey]
    ring

theorem probability_stall_le (hAttacker : 0 < probabilityAttacker)
    (hHonest : probabilityAttacker < probabilityHonest) (hSum : probabilityAttacker + probabilityHonest ≤ 1)
    (leadStart : ℤ) (countSlots : ℕ) :
    probabilityEvent probabilityAttacker probabilityHonest countSlots
        (fun slots => 0 ≤ (List.foldl stepRace (startRace leadStart) (List.ofFn slots)).lead) ≤
      factorStall probabilityAttacker probabilityHonest ^ leadStart *
        ratioStall probabilityAttacker probabilityHonest ^ countSlots := by
  have hOne : 1 ≤ factorStall probabilityAttacker probabilityHonest := by
    rw [factorStall, Real.one_le_sqrt, one_le_div hAttacker]
    exact hHonest.le
  refine le_of_le_of_eq ?_ (sum_potential_stall hAttacker hHonest countSlots (startRace leadStart))
  unfold probabilityEvent
  refine Finset.sum_le_sum fun slots _ => ?_
  have hMass : 0 ≤ ∏ index, probabilitySlot probabilityAttacker probabilityHonest (slots index) :=
    Finset.prod_nonneg fun index _ => by
      cases slots index <;> simp only [probabilitySlot] <;> linarith
  split_ifs with hStall
  · exact le_mul_of_one_le_right hMass (one_le_zpow₀ hOne hStall)
  · exact mul_nonneg hMass (zpow_pos (by linarith) _).le
