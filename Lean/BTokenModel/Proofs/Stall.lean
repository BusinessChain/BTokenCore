import BTokenModel.Proofs.Race

namespace BTokenModel

namespace NodeForkChoice

variable {β σ : Type}

theorem foldl_stepRace_lead : ∀ (s : StateRace) (slots : List Slot),
    (slots.foldl stepRace s).lead = s.lead + (slots.count .attacker : Int) - (slots.count .honest : Int)
  | s, [] => by simp
  | s, slot :: slots => by
    have h := foldl_stepRace_lead (stepRace s slot) slots
    simp only [List.foldl_cons]
    rw [h]
    cases slot <;> simp [stepRace] <;> omega

theorem stall_is_race (S : RaceSetting β σ)
    (hRoot : S.headerRoot.hashPrevious = none) (hRootHeight : S.headerRoot.height = 0)
    (hEvents : IsBitcoinStack S.headerRoot.hashBlockBitcoin (S.eventsBefore ++ S.eventsRace))
    (hAccept : ∀ (state : σ) (header : HeaderAnchored) (block : β), header.hash ∈ S.hashesHonest →
      ∃ stateNext, S.accept state header block = .ok stateNext)
    (hRejected : ∀ hash, EventForkChoice.blockBTokenRejected hash ∈ S.eventsBefore ++ S.eventsRace → hash ∉ S.hashesHonest)
    (hBlocks : ∀ k ≤ S.eventsRace.length, ∀ header ∈ (S.node k).headers, IsHonest S.hashesHonest (S.node k) header →
      S.FinalHeader k header → ((S.node k).findBlock header).isSome)
    (hDeep : ∀ k ≤ S.eventsRace.length, ∃ ancestor ∈ (S.node k).lineage (S.node k).tip,
      IsHonest S.hashesHonest (S.node k) ancestor ∧ (S.node k).tip.height ≤ ancestor.height + 2048)
    (k : Nat) (hk : k ≤ S.eventsRace.length)
    (hStall : ∀ header ∈ (S.node k).lineage (S.node k).tip, IsHonest S.hashesHonest (S.node k) header →
      header ∈ (S.node 0).headers) :
    0 ≤ (List.foldl stepRace (startRace S.leadStartStall) (S.slots k)).lead := by
  have H : S.Hyp := ⟨hRoot, hRootHeight, hEvents, hAccept, hRejected, hDeep⟩
  have hIk := S.inv_at hRoot hEvents k
  have hhon := S.honest_count_le H hBlocks hk
  let M := RaceSetting.heightTallest (S.node 0).headers fun (_ : HeaderAnchored) => True
  have htipb := S.tip_bound H hk M (fun z hz hq => by
    by_cases hzr : z = S.headerRoot
    · rw [hzr, hRootHeight]; omega
    · rcases hq with h | h | ⟨i, hi⟩
      · exact absurd h hzr
      · exact le_heightTallest (hStall z hz h) trivial
      · have hzm := lineage_sub _ _ hIk.validated.1 z hz
        exact le_heightTallest (S.origin_none H hk hzm hzr hi).1 trivial)
  have hcH := count_filterMap_eq (S.slot k) .honest (List.range k)
  have hcA := count_filterMap_eq (S.slot k) .attacker (List.range k)
  rw [foldl_stepRace_lead]
  simp only [startRace, RaceSetting.leadStartStall]
  rw [RaceSetting.slots, hcH, hcA]
  have hM : M = RaceSetting.heightTallest (S.node 0).headers fun (_ : HeaderAnchored) => True := rfl
  rw [← hM]
  omega

end NodeForkChoice

end BTokenModel
