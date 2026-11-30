import Mathlib
import BTokenModel.Proofs.ForkChoice
import BTokenModel.Proofs.Ledger

namespace BTokenModel

open NodeForkChoice

def inputAnchor (hashBlockBitcoin : ByteArray) (anchor : TXOutputTokenAnchor) : ByteArray :=
  hashBlockBitcoin ++ anchor.hashBlockReferenced ++ anchor.hashBlockPreviousReferenced

def inputsCompeting (hashBlockBitcoin iDToken : ByteArray) (anchors : List TXOutputTokenAnchor) : Finset ByteArray :=
  ((anchors.filter fun (anchor : TXOutputTokenAnchor) => anchor.iDToken = iDToken).map
    (inputAnchor hashBlockBitcoin)).toFinset

theorem mem_inputsCompeting {hashBlockBitcoin iDToken input : ByteArray} {anchors : List TXOutputTokenAnchor} :
    input ∈ inputsCompeting hashBlockBitcoin iDToken anchors ↔
      ∃ anchor ∈ anchors, anchor.iDToken = iDToken ∧ inputAnchor hashBlockBitcoin anchor = input := by
  simp [inputsCompeting, and_assoc]

theorem isLessThan_asymm {a b : ByteArray} (h : isLessThan a b = true) : isLessThan b a = false := by
  cases hba : isLessThan b a
  · rfl
  · have := isLessThan_trans h hba
    rw [isLessThan_irrefl] at this
    exact absurd this Bool.false_ne_true

def WinnersSmallest (sha256 : ByteArray → ByteArray) (hashBlockBitcoin iDToken : ByteArray)
    (anchorsDrawn : List TXOutputTokenAnchor) (winners : List (ByteArray × TXOutputTokenAnchor)) : Prop :=
  (winners.map fun (winner : ByteArray × TXOutputTokenAnchor) => winner.2.iDToken).Nodup ∧
  (∀ winner ∈ winners, winner.1 = sha256 (inputAnchor hashBlockBitcoin winner.2)) ∧
  (∀ winner ∈ winners, winner.2.iDToken = iDToken → winner.2 ∈ anchorsDrawn ∧
    ∀ anchor ∈ anchorsDrawn, anchor.iDToken = iDToken →
      inputAnchor hashBlockBitcoin anchor ≠ inputAnchor hashBlockBitcoin winner.2 →
      isLessThan winner.1 (sha256 (inputAnchor hashBlockBitcoin anchor)) = true) ∧
  (∀ anchor ∈ anchorsDrawn, anchor.iDToken = iDToken → ∃ winner ∈ winners, winner.2.iDToken = iDToken)

theorem winnersSmallest_winnerStep {sha256 : ByteArray → ByteArray} {hashBlockBitcoin iDToken : ByteArray}
    {anchorsDrawn : List TXOutputTokenAnchor} {winners : List (ByteArray × TXOutputTokenAnchor)}
    (anchor : TXOutputTokenAnchor)
    (hInjective : ∀ anchorDrawn ∈ anchorsDrawn, anchorDrawn.iDToken = iDToken → anchor.iDToken = iDToken →
      inputAnchor hashBlockBitcoin anchorDrawn ≠ inputAnchor hashBlockBitcoin anchor →
      sha256 (inputAnchor hashBlockBitcoin anchorDrawn) ≠ sha256 (inputAnchor hashBlockBitcoin anchor))
    (h : WinnersSmallest sha256 hashBlockBitcoin iDToken anchorsDrawn winners) :
    WinnersSmallest sha256 hashBlockBitcoin iDToken (anchorsDrawn ++ [anchor])
      (winnerStep sha256 hashBlockBitcoin winners anchor) := by
  obtain ⟨hNodup, hScore, hSmallest, hExists⟩ := h
  refine ⟨winnerStep_nodup sha256 hashBlockBitcoin winners anchor hNodup, ?_⟩
  unfold winnerStep
  dsimp only
  split
  · next hFind =>
    rw [List.find?_eq_none] at hFind
    simp only [bytesEqual_eq, decide_eq_true_eq] at hFind
    refine ⟨?_, ?_, ?_⟩
    · intro winner hWinner
      rw [List.mem_append, List.mem_singleton] at hWinner
      rcases hWinner with hWinner | rfl
      · exact hScore winner hWinner
      · rfl
    · intro winner hWinner hToken
      rw [List.mem_append, List.mem_singleton] at hWinner
      rcases hWinner with hWinner | rfl
      · obtain ⟨hDrawn, hLess⟩ := hSmallest winner hWinner hToken
        refine ⟨List.mem_append_left _ hDrawn, ?_⟩
        intro a ha haToken hne
        rw [List.mem_append, List.mem_singleton] at ha
        rcases ha with ha | rfl
        · exact hLess a ha haToken hne
        · exact absurd (hToken.trans haToken.symm) (hFind winner hWinner)
      · refine ⟨List.mem_append_right _ (List.mem_singleton_self _), ?_⟩
        intro a ha haToken hne
        rw [List.mem_append, List.mem_singleton] at ha
        rcases ha with ha | rfl
        · obtain ⟨w, hw, hwToken⟩ := hExists a ha haToken
          exact absurd (hwToken.trans hToken.symm) (hFind w hw)
        · exact absurd rfl hne
    · intro a ha haToken
      rw [List.mem_append, List.mem_singleton] at ha
      rcases ha with ha | rfl
      · obtain ⟨w, hw, hwToken⟩ := hExists a ha haToken
        exact ⟨w, List.mem_append_left _ hw, hwToken⟩
      · exact ⟨_, List.mem_append_right _ (List.mem_singleton_self _), haToken⟩
  · next scoreWinner anchorWinner hFind =>
    have hMem := List.mem_of_find?_eq_some hFind
    have hSame := List.find?_some hFind
    simp only [bytesEqual_eq, decide_eq_true_eq] at hSame
    have hScoreWinner : scoreWinner = sha256 (inputAnchor hashBlockBitcoin anchorWinner) := hScore _ hMem
    split
    · next hLess =>
      have hImage : ∀ w ∈ winners, w.2.iDToken = iDToken → ∃ winner ∈ winners.map
          (fun (winner : ByteArray × TXOutputTokenAnchor) =>
            if bytesEqual winner.2.iDToken anchor.iDToken = true then
              (sha256 (hashBlockBitcoin ++ anchor.hashBlockReferenced ++ anchor.hashBlockPreviousReferenced), anchor)
            else winner), winner.2.iDToken = iDToken := by
        intro w hw hwToken
        refine ⟨_, List.mem_map_of_mem hw, ?_⟩
        by_cases hwSame : bytesEqual w.2.iDToken anchor.iDToken = true
        · simp only [hwSame, ↓reduceIte]
          simp only [bytesEqual_eq, decide_eq_true_eq] at hwSame
          exact hwSame.symm.trans hwToken
        · simp only [hwSame, Bool.false_eq_true, ↓reduceIte]
          exact hwToken
      refine ⟨?_, ?_, ?_⟩
      · intro winner hWinner
        obtain ⟨w, hw, rfl⟩ := List.mem_map.mp hWinner
        by_cases hwSame : bytesEqual w.2.iDToken anchor.iDToken = true
        · simp only [hwSame, ↓reduceIte]
          rfl
        · simp only [hwSame, Bool.false_eq_true, ↓reduceIte]
          exact hScore w hw
      · intro winner hWinner hToken
        obtain ⟨w, hw, rfl⟩ := List.mem_map.mp hWinner
        by_cases hwSame : bytesEqual w.2.iDToken anchor.iDToken = true
        · simp only [hwSame, ↓reduceIte] at hToken ⊢
          refine ⟨List.mem_append_right _ (List.mem_singleton_self _), ?_⟩
          intro a ha haToken hne
          rw [List.mem_append, List.mem_singleton] at ha
          rcases ha with ha | rfl
          · have hWinnerToken : anchorWinner.iDToken = iDToken := hSame.trans hToken
            by_cases hEq : inputAnchor hashBlockBitcoin a = inputAnchor hashBlockBitcoin anchorWinner
            · rw [hEq, ← hScoreWinner]
              exact hLess
            · exact isLessThan_trans hLess ((hSmallest _ hMem hWinnerToken).2 a ha haToken hEq)
          · exact absurd rfl hne
        · simp only [hwSame, Bool.false_eq_true, ↓reduceIte] at hToken ⊢
          simp only [bytesEqual_eq, decide_eq_true_eq] at hwSame
          obtain ⟨hDrawn, hLessOld⟩ := hSmallest w hw hToken
          refine ⟨List.mem_append_left _ hDrawn, ?_⟩
          intro a ha haToken hne
          rw [List.mem_append, List.mem_singleton] at ha
          rcases ha with ha | rfl
          · exact hLessOld a ha haToken hne
          · exact absurd (hToken.trans haToken.symm) hwSame
      · intro a ha haToken
        rw [List.mem_append, List.mem_singleton] at ha
        rcases ha with ha | rfl
        · obtain ⟨w, hw, hwToken⟩ := hExists a ha haToken
          exact hImage w hw hwToken
        · exact hImage _ hMem (hSame.trans haToken)
    · next hNotLess =>
      refine ⟨hScore, ?_, ?_⟩
      · intro winner hWinner hToken
        obtain ⟨hDrawn, hLess⟩ := hSmallest winner hWinner hToken
        refine ⟨List.mem_append_left _ hDrawn, ?_⟩
        intro a ha haToken hne
        rw [List.mem_append, List.mem_singleton] at ha
        rcases ha with ha | rfl
        · exact hLess a ha haToken hne
        · have hEq : winner = (scoreWinner, anchorWinner) :=
            List.inj_on_of_nodup_map hNodup hWinner hMem (hToken.trans (hSame.trans haToken).symm)
          subst hEq
          refine isLessThan_total (Bool.eq_false_iff.mpr hNotLess) ?_
          rw [hScoreWinner]
          exact (hInjective anchorWinner hDrawn (hSame.trans haToken) haToken hne.symm).symm
      · intro a ha haToken
        rw [List.mem_append, List.mem_singleton] at ha
        rcases ha with ha | rfl
        · exact hExists a ha haToken
        · exact ⟨_, hMem, hSame.trans haToken⟩

theorem winnersSmallest_foldl (sha256 : ByteArray → ByteArray) (hashBlockBitcoin iDToken : ByteArray)
    (anchors : List TXOutputTokenAnchor)
    (hInjective : ∀ a ∈ anchors, ∀ b ∈ anchors, a.iDToken = iDToken → b.iDToken = iDToken →
      inputAnchor hashBlockBitcoin a ≠ inputAnchor hashBlockBitcoin b →
      sha256 (inputAnchor hashBlockBitcoin a) ≠ sha256 (inputAnchor hashBlockBitcoin b)) :
    WinnersSmallest sha256 hashBlockBitcoin iDToken anchors (anchors.foldl (winnerStep sha256 hashBlockBitcoin) []) := by
  induction anchors using List.reverseRecOn with
  | nil => exact ⟨List.nodup_nil, by simp, by simp, by simp⟩
  | append_singleton anchors anchor ih =>
    rw [List.foldl_append, List.foldl_cons, List.foldl_nil]
    exact winnersSmallest_winnerStep anchor
      (fun a ha haToken hToken hne => hInjective a (List.mem_append_left _ ha) anchor
        (List.mem_append_right _ (List.mem_singleton_self _)) haToken hToken hne)
      (ih fun a ha b hb => hInjective a (List.mem_append_left _ ha) b (List.mem_append_left _ hb))

theorem drawAnchorsWinner_smallest (sha256 : ByteArray → ByteArray) (hashBlockBitcoin iDToken : ByteArray)
    (anchors : List TXOutputTokenAnchor)
    (hInjective : Set.InjOn sha256 (inputsCompeting hashBlockBitcoin iDToken anchors)) :
    (∀ winner ∈ drawAnchorsWinner sha256 hashBlockBitcoin anchors, winner.iDToken = iDToken →
      inputAnchor hashBlockBitcoin winner ∈ inputsCompeting hashBlockBitcoin iDToken anchors ∧
      ∀ input ∈ inputsCompeting hashBlockBitcoin iDToken anchors, input ≠ inputAnchor hashBlockBitcoin winner →
        isLessThan (sha256 (inputAnchor hashBlockBitcoin winner)) (sha256 input) = true) ∧
    ((inputsCompeting hashBlockBitcoin iDToken anchors).Nonempty →
      ∃ winner ∈ drawAnchorsWinner sha256 hashBlockBitcoin anchors, winner.iDToken = iDToken) := by
  obtain ⟨-, hScore, hSmallest, hExists⟩ := winnersSmallest_foldl sha256 hashBlockBitcoin iDToken anchors
    (fun a ha b hb haToken hbToken hne he => hne (hInjective
      (mem_inputsCompeting.mpr ⟨a, ha, haToken, rfl⟩) (mem_inputsCompeting.mpr ⟨b, hb, hbToken, rfl⟩) he))
  rw [drawAnchorsWinner_eq]
  refine ⟨?_, ?_⟩
  · intro winner hWinner hToken
    obtain ⟨w, hw, rfl⟩ := List.mem_map.mp hWinner
    obtain ⟨hDrawn, hLess⟩ := hSmallest w hw hToken
    refine ⟨mem_inputsCompeting.mpr ⟨w.2, hDrawn, hToken, rfl⟩, ?_⟩
    intro input hInput hne
    obtain ⟨a, ha, haToken, rfl⟩ := mem_inputsCompeting.mp hInput
    rw [← hScore w hw]
    exact hLess a ha haToken hne
  · intro ⟨input, hInput⟩
    obtain ⟨a, ha, haToken, -⟩ := mem_inputsCompeting.mp hInput
    obtain ⟨w, hw, hwToken⟩ := hExists a ha haToken
    exact ⟨w.2, List.mem_map_of_mem hw, hwToken⟩

abbrev Score := Fin LENGTH_HASH256 → UInt8

def bytesScore (score : Score) : ByteArray :=
  ⟨Array.ofFn score⟩

theorem bytesScore_injective : Function.Injective bytesScore := by
  intro score1 score2 h
  have hList := congrArg (fun (bytes : ByteArray) => bytes.data.toList) h
  simp only [bytesScore, Array.toList_ofFn] at hList
  exact List.ofFn_injective hList

def sha256Oracle (inputs : Finset ByteArray) (assignment : inputs ↪ Score) (sha256Elsewhere : ByteArray → ByteArray)
    (input : ByteArray) : ByteArray :=
  if hInput : input ∈ inputs then bytesScore (assignment ⟨input, hInput⟩) else sha256Elsewhere input

theorem sha256Oracle_of_mem {inputs : Finset ByteArray} {assignment : inputs ↪ Score}
    {sha256Elsewhere : ByteArray → ByteArray} {input : ByteArray} (hInput : input ∈ inputs) :
    sha256Oracle inputs assignment sha256Elsewhere input = bytesScore (assignment ⟨input, hInput⟩) := by
  simp [sha256Oracle, hInput]

theorem sha256Oracle_injOn (inputs : Finset ByteArray) (assignment : inputs ↪ Score)
    (sha256Elsewhere : ByteArray → ByteArray) : Set.InjOn (sha256Oracle inputs assignment sha256Elsewhere) inputs := by
  intro input1 hInput1 input2 hInput2 h
  rw [sha256Oracle_of_mem hInput1, sha256Oracle_of_mem hInput2] at h
  exact congrArg Subtype.val (assignment.injective (bytesScore_injective h))

def winsMiner (sha256 : ByteArray → ByteArray) (hashBlockBitcoin iDToken : ByteArray)
    (anchors : List TXOutputTokenAnchor) (inputsMiner : Finset ByteArray) : Prop :=
  ∃ winner ∈ drawAnchorsWinner sha256 hashBlockBitcoin anchors,
    winner.iDToken = iDToken ∧ inputAnchor hashBlockBitcoin winner ∈ inputsMiner

open Classical in
noncomputable def probabilityWin (hashBlockBitcoin iDToken : ByteArray) (anchors : List TXOutputTokenAnchor)
    (sha256Elsewhere : ByteArray → ByteArray) (inputsMiner : Finset ByteArray) : ℝ :=
  let inputs := inputsCompeting hashBlockBitcoin iDToken anchors
  ((Finset.univ.filter fun (assignment : inputs ↪ Score) =>
      winsMiner (sha256Oracle inputs assignment sha256Elsewhere) hashBlockBitcoin iDToken anchors inputsMiner).card : ℝ) /
    Fintype.card (inputs ↪ Score)

noncomputable def shareMiner (hashBlockBitcoin iDToken : ByteArray) (anchors : List TXOutputTokenAnchor)
    (inputsMiner : Finset ByteArray) : ℝ :=
  let inputs := inputsCompeting hashBlockBitcoin iDToken anchors
  ((inputs ∩ inputsMiner).card : ℝ) / inputs.card

open Classical in
noncomputable def assignmentsSmallest (inputs : Finset ByteArray) (sha256Elsewhere : ByteArray → ByteArray) (input : ByteArray) :
    Finset (inputs ↪ Score) :=
  Finset.univ.filter fun (assignment : inputs ↪ Score) => ∀ other ∈ inputs, other ≠ input →
    isLessThan (sha256Oracle inputs assignment sha256Elsewhere input)
      (sha256Oracle inputs assignment sha256Elsewhere other) = true

theorem mem_assignmentsSmallest {inputs : Finset ByteArray} {sha256Elsewhere : ByteArray → ByteArray}
    {input : ByteArray} {assignment : inputs ↪ Score} :
    assignment ∈ assignmentsSmallest inputs sha256Elsewhere input ↔ ∀ other ∈ inputs, other ≠ input →
      isLessThan (sha256Oracle inputs assignment sha256Elsewhere input)
        (sha256Oracle inputs assignment sha256Elsewhere other) = true := by
  simp [assignmentsSmallest]

theorem assignmentsSmallest_disjoint (inputs : Finset ByteArray) (sha256Elsewhere : ByteArray → ByteArray) :
    (inputs : Set ByteArray).PairwiseDisjoint (assignmentsSmallest inputs sha256Elsewhere) := by
  intro input1 hInput1 input2 hInput2 hne
  rw [Function.onFun, Finset.disjoint_left]
  intro assignment h1 h2
  have hLess := mem_assignmentsSmallest.mp h1 input2 hInput2 (Ne.symm hne)
  have hGreater := mem_assignmentsSmallest.mp h2 input1 hInput1 hne
  rw [isLessThan_asymm hLess] at hGreater
  exact Bool.false_ne_true hGreater

theorem card_assignmentsSmallest_le {inputs : Finset ByteArray} (sha256Elsewhere : ByteArray → ByteArray)
    {input1 input2 : ByteArray} (hInput1 : input1 ∈ inputs) (hInput2 : input2 ∈ inputs) :
    (assignmentsSmallest inputs sha256Elsewhere input1).card ≤ (assignmentsSmallest inputs sha256Elsewhere input2).card := by
  let swap := Equiv.swap (⟨input1, hInput1⟩ : inputs) ⟨input2, hInput2⟩
  have hOracle : ∀ (assignment : inputs ↪ Score) (input : ByteArray) (hInput : input ∈ inputs),
      sha256Oracle inputs (swap.toEmbedding.trans assignment) sha256Elsewhere input =
        sha256Oracle inputs assignment sha256Elsewhere (swap ⟨input, hInput⟩) := by
    intro assignment input hInput
    rw [sha256Oracle_of_mem hInput, sha256Oracle_of_mem (swap ⟨input, hInput⟩).2]
    rfl
  have hInvolutive : ∀ input, swap (swap input) = input := Equiv.swap_apply_self _ _
  refine Finset.card_le_card_of_injOn (fun (assignment : inputs ↪ Score) => swap.toEmbedding.trans assignment) ?_ ?_
  · intro assignment hAssignment
    rw [Finset.mem_coe, mem_assignmentsSmallest] at hAssignment ⊢
    intro other hOther hne
    have hSwap2 : swap ⟨input2, hInput2⟩ = ⟨input1, hInput1⟩ := Equiv.swap_apply_right _ _
    have hSwapOther : (swap ⟨other, hOther⟩).val ≠ input1 := by
      intro he
      apply hne
      have : swap ⟨other, hOther⟩ = swap ⟨input2, hInput2⟩ := by rw [hSwap2]; exact Subtype.ext he
      exact congrArg Subtype.val (swap.injective this)
    rw [hOracle assignment input2 hInput2, hOracle assignment other hOther, hSwap2]
    exact hAssignment _ (swap ⟨other, hOther⟩).2 hSwapOther
  · intro assignment1 _ assignment2 _ h
    refine Function.Embedding.ext fun input => ?_
    have := DFunLike.congr_fun h (swap input)
    simpa [hInvolutive] using this

theorem probabilityWin_eq_shareMiner (hashBlockBitcoin iDToken : ByteArray) (anchors : List TXOutputTokenAnchor)
    (sha256Elsewhere : ByteArray → ByteArray) (inputsMiner : Finset ByteArray)
    (hCompeting : ∃ anchor ∈ anchors, anchor.iDToken = iDToken)
    (hCount : (inputsCompeting hashBlockBitcoin iDToken anchors).card ≤ 2 ^ (8 * LENGTH_HASH256)) :
    probabilityWin hashBlockBitcoin iDToken anchors sha256Elsewhere inputsMiner =
      shareMiner hashBlockBitcoin iDToken anchors inputsMiner := by
  classical
  unfold probabilityWin shareMiner
  dsimp only
  set inputs := inputsCompeting hashBlockBitcoin iDToken anchors
  obtain ⟨anchor, hAnchor, hToken⟩ := hCompeting
  have hInputAnchor : inputAnchor hashBlockBitcoin anchor ∈ inputs :=
    mem_inputsCompeting.mpr ⟨anchor, hAnchor, hToken, rfl⟩
  have hSmallestWinner : ∀ (assignment : inputs ↪ Score),
      ∀ winner ∈ drawAnchorsWinner (sha256Oracle inputs assignment sha256Elsewhere) hashBlockBitcoin anchors,
        winner.iDToken = iDToken → inputAnchor hashBlockBitcoin winner ∈ inputs ∧
          assignment ∈ assignmentsSmallest inputs sha256Elsewhere (inputAnchor hashBlockBitcoin winner) := by
    intro assignment winner hWinner hWinnerToken
    obtain ⟨hSmallest, -⟩ := drawAnchorsWinner_smallest (sha256Oracle inputs assignment sha256Elsewhere)
      hashBlockBitcoin iDToken anchors (sha256Oracle_injOn inputs assignment sha256Elsewhere)
    obtain ⟨hInput, hLess⟩ := hSmallest winner hWinner hWinnerToken
    exact ⟨hInput, mem_assignmentsSmallest.mpr hLess⟩
  have hWinnerExists : ∀ (assignment : inputs ↪ Score),
      ∃ winner ∈ drawAnchorsWinner (sha256Oracle inputs assignment sha256Elsewhere) hashBlockBitcoin anchors,
        winner.iDToken = iDToken :=
    fun assignment => (drawAnchorsWinner_smallest (sha256Oracle inputs assignment sha256Elsewhere) hashBlockBitcoin
      iDToken anchors (sha256Oracle_injOn inputs assignment sha256Elsewhere)).2 ⟨_, hInputAnchor⟩
  have hDisjoint := assignmentsSmallest_disjoint inputs sha256Elsewhere
  have hFilter : (Finset.univ.filter fun (assignment : inputs ↪ Score) =>
      winsMiner (sha256Oracle inputs assignment sha256Elsewhere) hashBlockBitcoin iDToken anchors inputsMiner) =
        (inputs ∩ inputsMiner).biUnion (assignmentsSmallest inputs sha256Elsewhere) := by
    ext assignment
    rw [Finset.mem_filter, Finset.mem_biUnion]
    constructor
    · rintro ⟨-, winner, hWinner, hWinnerToken, hMiner⟩
      obtain ⟨hInput, hSmallest⟩ := hSmallestWinner assignment winner hWinner hWinnerToken
      exact ⟨_, Finset.mem_inter.mpr ⟨hInput, hMiner⟩, hSmallest⟩
    · intro ⟨input, hInput, hSmallest⟩
      obtain ⟨hInputCompeting, hInputMiner⟩ := Finset.mem_inter.mp hInput
      obtain ⟨winner, hWinner, hWinnerToken⟩ := hWinnerExists assignment
      obtain ⟨hInputWinner, hSmallestWinnerInput⟩ := hSmallestWinner assignment winner hWinner hWinnerToken
      have hEq : input = inputAnchor hashBlockBitcoin winner := by
        by_contra hne
        exact Finset.disjoint_left.mp (hDisjoint hInputCompeting hInputWinner hne) hSmallest hSmallestWinnerInput
      exact ⟨Finset.mem_univ _, winner, hWinner, hWinnerToken, hEq ▸ hInputMiner⟩
  have hUniv : (Finset.univ : Finset (inputs ↪ Score)) = inputs.biUnion (assignmentsSmallest inputs sha256Elsewhere) := by
    ext assignment
    simp only [Finset.mem_univ, Finset.mem_biUnion, true_iff]
    obtain ⟨winner, hWinner, hWinnerToken⟩ := hWinnerExists assignment
    exact ⟨_, hSmallestWinner assignment winner hWinner hWinnerToken⟩
  have hCard : ∀ inputsSubset ⊆ inputs, (inputsSubset.biUnion (assignmentsSmallest inputs sha256Elsewhere)).card =
      inputsSubset.card * (assignmentsSmallest inputs sha256Elsewhere (inputAnchor hashBlockBitcoin anchor)).card := by
    intro inputsSubset hSubset
    rw [Finset.card_biUnion (hDisjoint.subset (by exact_mod_cast hSubset)), Finset.sum_congr rfl
      fun input hInput => le_antisymm (card_assignmentsSmallest_le sha256Elsewhere (hSubset hInput) hInputAnchor)
        (card_assignmentsSmallest_le sha256Elsewhere hInputAnchor (hSubset hInput)), Finset.sum_const, smul_eq_mul]
  have hTotal : Fintype.card (inputs ↪ Score) ≠ 0 := by
    have hNonempty : Nonempty (inputs ↪ Score) := by
      refine Function.Embedding.nonempty_of_card_le ?_
      rw [Fintype.card_coe]
      refine hCount.trans (le_of_eq ?_)
      rw [Fintype.card_fun, Fintype.card_fin, ← FinEnum.card_eq_fintypeCard, FinEnum.card_UInt8, ← pow_mul]
    exact Fintype.card_ne_zero
  rw [hFilter, hCard _ Finset.inter_subset_left, ← Finset.card_univ, hUniv, hCard _ subset_rfl]
  rw [← Finset.card_univ, hUniv, hCard _ subset_rfl] at hTotal
  push_cast
  exact mul_div_mul_right _ _ (by exact_mod_cast right_ne_zero_of_mul hTotal)

end BTokenModel
