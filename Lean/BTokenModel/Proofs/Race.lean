import BTokenModel.Proofs.ForkChoice
import BTokenModel.Race

namespace BTokenModel

namespace NodeForkChoice

variable {β σ : Type}

def IsHonest (hashesHonest : List ByteArray) (n : NodeForkChoice β σ) (x : HeaderAnchored) : Prop :=
  (n.lineage x).map HeaderAnchored.hash <+: hashesHonest

def stackOriginNext (stack : List (ByteArray × Option Nat)) (origin : Option Nat) :
    EventForkChoice β → List (ByteArray × Option Nat)
  | .blockBitcoin hash _ => stack ++ [(hash, origin)]
  | .rollBackBlockBitcoin _ => stack.dropLast
  | .blockBToken _ _ => stack
  | .blockBTokenRejected _ => stack

def insertedNode (n : NodeForkChoice β σ) (sha256 : ByteArray → ByteArray) (iDToken : ByteArray) (hash : ByteArray)
    (anchors : List TXOutputTokenAnchor) : NodeForkChoice β σ :=
  ((drawAnchorsWinner sha256 hash anchors).filter fun (anchor : TXOutputTokenAnchor) => bytesEqual anchor.iDToken iDToken).foldl
    (fun (current : NodeForkChoice β σ) (anchor : TXOutputTokenAnchor) => current.insertHeaderPlaceholder hash anchor) n

structure RaceSetting (β σ : Type) where
  headerRoot : HeaderAnchored
  stateRoot : σ
  sha256 : ByteArray → ByteArray
  iDToken : ByteArray
  accept : σ → HeaderAnchored → β → Except String σ
  installAt : HeaderAnchored → σ
  eventsBefore : List (EventForkChoice β)
  eventsRace : List (EventForkChoice β)
  hashesHonest : List ByteArray

namespace RaceSetting

variable (S : RaceSetting β σ)

def node (k : Nat) : NodeForkChoice β σ :=
  run S.headerRoot S.stateRoot S.sha256 S.iDToken S.accept S.installAt (S.eventsBefore ++ S.eventsRace.take k)

def history (k : Nat) : List (ByteArray × List TXOutputTokenAnchor) × Nat :=
  historyBitcoin (S.eventsBefore ++ S.eventsRace.take k)

def origins : Nat → List (ByteArray × Option Nat)
  | 0 => S.eventsBefore.foldl (fun (o : List (ByteArray × Option Nat)) (e : EventForkChoice β) => stackOriginNext o none e) []
  | k + 1 =>
    match S.eventsRace[k]? with
    | some e => stackOriginNext (origins k) (some k) e
    | none => origins k

def inserted (j : Nat) (hash : ByteArray) (anchors : List TXOutputTokenAnchor) : NodeForkChoice β σ :=
  insertedNode (S.node j) S.sha256 S.iDToken hash anchors

def headersNew (j : Nat) (hash : ByteArray) (anchors : List TXOutputTokenAnchor) : List HeaderAnchored :=
  (S.inserted j hash anchors).headers.drop (S.node j).headers.length

open Classical in
noncomputable def classify (j : Nat) (hash : ByteArray) (anchors : List TXOutputTokenAnchor) : Slot :=
  match S.headersNew j hash anchors with
  | [] => .wasted
  | x :: _ => if IsHonest S.hashesHonest (S.inserted j hash anchors) x then .honest else .attacker

def FinalEvent (k j : Nat) : Prop :=
  ∃ i hash, (S.origins k)[i]? = some (hash, some j) ∧ i + 7 ≤ (S.history k).2

def FinalHeader (k : Nat) (x : HeaderAnchored) : Prop :=
  ∃ i, IndexOf (S.history k).1 x.hashBlockBitcoin i ∧ i + 7 ≤ (S.history k).2

def FinalRace (k : Nat) (x : HeaderAnchored) : Prop :=
  ∃ i j, (S.origins k)[i]? = some (x.hashBlockBitcoin, some j) ∧ i + 7 ≤ (S.history k).2

open Classical in
noncomputable def slot (k j : Nat) : Option Slot :=
  match S.eventsRace[j]? with
  | some (.blockBitcoin hash anchors) => if S.FinalEvent k j then some (S.classify j hash anchors) else none
  | _ => none

noncomputable def slots (k : Nat) : List Slot :=
  (List.range k).filterMap (S.slot k)

open Classical in
noncomputable def heightTallest (headers : List HeaderAnchored) (p : HeaderAnchored → Prop) : Nat :=
  (headers.filter fun (x : HeaderAnchored) => decide (p x)).foldl (fun (a : Nat) (x : HeaderAnchored) => max a x.height) 0

noncomputable def heightHonestStart : Nat :=
  heightTallest (S.node 0).headers fun (x : HeaderAnchored) => IsHonest S.hashesHonest (S.node 0) x ∧ S.FinalHeader 0 x

noncomputable def leadStartReversal (payment : HeaderAnchored) : Int :=
  (max (heightTallest (S.node 0).headers fun (x : HeaderAnchored) =>
    ¬IsHonest S.hashesHonest (S.node 0) x ∧ ∀ y ∈ (S.node 0).lineage x, y.hash ≠ payment.hash) (payment.height - 1) : Nat) -
    (S.heightHonestStart : Int) + 6

noncomputable def leadStartForged : Int :=
  (heightTallest (S.node 0).headers fun (x : HeaderAnchored) => ¬IsHonest S.hashesHonest (S.node 0) x : Nat) -
    (S.heightHonestStart : Int) + 6

noncomputable def leadStartStall : Int :=
  (heightTallest (S.node 0).headers fun (_ : HeaderAnchored) => True : Nat) - (S.heightHonestStart : Int) + 6

end RaceSetting

theorem lineage_positions {r : HeaderAnchored} {n : NodeForkChoice β σ} (ht : Tree r n) (hRootHeight : r.height = 0) :
    ∀ x, x ∈ n.headers → (n.lineage x).length = x.height + 1 ∧
      ∀ i, i < (n.lineage x).length → ((n.lineage x)[i]?).map HeaderAnchored.height = some i := by
  apply lineage_induct n
  · intro x h hx
    have hxr : x = r := by
      refine Classical.byContradiction fun hr => ?_
      have ⟨p, _, _, _, hl⟩ := ht.parent hx hr
      rw [h] at hl
      have h2 : [] ++ [x] = n.lineage p ++ [x] := hl
      have h3 := (List.append_inj' h2 rfl).1
      have := mem_lineage_self n p
      rw [← h3] at this
      simp at this
    subst hxr
    rw [h]
    refine ⟨by simp [hRootHeight], fun i hi => ?_⟩
    simp at hi
    subst hi
    simp [hRootHeight]
  · intro x p hp _ h ih hx
    have hpm := (findPrevious_some hp).1
    have hph := ht.previous hx hp
    have ⟨hl, hi⟩ := ih hpm
    rw [h]
    refine ⟨by simp [hl]; omega, fun i hi' => ?_⟩
    simp only [List.length_append, List.length_singleton] at hi'
    rcases Nat.lt_or_ge i (n.lineage p).length with h1 | h1
    · rw [List.getElem?_append_left h1]
      exact hi i h1
    · have : i = (n.lineage p).length := by omega
      subst this
      rw [List.getElem?_append_right (Nat.le_refl _), Nat.sub_self]
      simp
      omega

theorem lineage_getElem_self {r : HeaderAnchored} {n : NodeForkChoice β σ} (ht : Tree r n) (hRootHeight : r.height = 0)
    {x : HeaderAnchored} (hx : x ∈ n.headers) : (n.lineage x)[x.height]? = some x := by
  have ⟨hl, _⟩ := lineage_positions ht hRootHeight x hx
  have ⟨A, hA⟩ := lineage_last n x
  rw [hA] at hl ⊢
  simp only [List.length_append, List.length_singleton] at hl
  rw [List.getElem?_append_right (by omega), show x.height - A.length = 0 by omega]
  rfl

theorem lineage_head {r : HeaderAnchored} {n : NodeForkChoice β σ} (ht : Tree r n) (hRootHeight : r.height = 0)
    {x : HeaderAnchored} (hx : x ∈ n.headers) : (n.lineage x)[0]? = some r := by
  have ⟨hl, hi⟩ := lineage_positions ht hRootHeight x hx
  have h0 := hi 0 (by omega)
  cases hy : (n.lineage x)[0]? with
  | none => rw [hy] at h0; cases h0
  | some y =>
    rw [hy] at h0
    simp at h0
    have hym : y ∈ n.headers := lineage_sub n x hx y (List.mem_of_getElem? hy)
    rw [eq_root_of_height ht hym (by omega)]

theorem root_mem_lineage {r : HeaderAnchored} {n : NodeForkChoice β σ} (ht : Tree r n) (hRootHeight : r.height = 0)
    {x : HeaderAnchored} (hx : x ∈ n.headers) : r ∈ n.lineage x :=
  List.mem_of_getElem? (lineage_head ht hRootHeight hx)

theorem honest_hash {hs : List ByteArray} {n : NodeForkChoice β σ} {x : HeaderAnchored} (h : IsHonest hs n x)
    {i : Nat} {y : HeaderAnchored} (hy : (n.lineage x)[i]? = some y) : hs[i]? = some y.hash := by
  obtain ⟨hi, hyi⟩ := List.getElem?_eq_some_iff.mp hy
  have := (List.prefix_iff_getElem?.mp h) i (by simpa using hi)
  rw [this]
  simp [hyi]

theorem honest_height_eq {hs : List ByteArray} {r : HeaderAnchored} {n : NodeForkChoice β σ} (ht : Tree r n)
    (hRootHeight : r.height = 0) {x y : HeaderAnchored} (hx : x ∈ n.headers) (hy : y ∈ n.headers)
    (hhx : IsHonest hs n x) (hhy : IsHonest hs n y) (he : x.height = y.height) : x = y := by
  have h1 := honest_hash hhx (lineage_getElem_self ht hRootHeight hx)
  have h2 := honest_hash hhy (lineage_getElem_self ht hRootHeight hy)
  rw [he, h2] at h1
  simp only [Option.some.injEq] at h1
  exact eq_of_hash_eq ht.unique hx hy h1.symm

theorem honest_of_mem_lineage {hs : List ByteArray} {n : NodeForkChoice β σ} {x y : HeaderAnchored}
    (h : IsHonest hs n x) (hy : y ∈ n.lineage x) : IsHonest hs n y := by
  obtain ⟨A, B, hAB⟩ := List.append_of_mem hy
  have hly := lineage_prefix n x A y B hAB
  unfold IsHonest at h ⊢
  rw [hAB] at h
  rw [hly]
  refine List.IsPrefix.trans ?_ h
  exact List.IsPrefix.map _ ⟨B, by simp⟩

theorem honest_hash_mem {hs : List ByteArray} {n : NodeForkChoice β σ} {x y : HeaderAnchored}
    (h : IsHonest hs n x) (hy : y ∈ n.lineage x) : y.hash ∈ hs :=
  h.subset (List.mem_map_of_mem hy)

theorem collect_sublist : ∀ (fuel : Nat) (hashes : List ByteArray) (cur : List HeaderAnchored),
    (cutOff.collect fuel hashes cur).Sublist cur
  | 0, _, _ => List.Sublist.refl _
  | fuel + 1, hashes, cur => by
    rw [collect_succ]
    split
    · exact (collect_sublist fuel _ _).trans List.filter_sublist
    · exact List.Sublist.refl _

theorem cutOff_sub (n : NodeForkChoice β σ) (H : HeaderAnchored) : (n.cutOff H).headers ⊆ n.headers :=
  (collect_sublist _ _ _).subset

theorem foldl_cutOff_sub : ∀ (roots : List HeaderAnchored) (c : NodeForkChoice β σ), (roots.foldl cutOff c).headers ⊆ c.headers
  | [], _ => fun _ h => h
  | R :: roots, c => fun _ hx => cutOff_sub c R (foldl_cutOff_sub roots (c.cutOff R) hx)

theorem dropForksDeep_sub (c : NodeForkChoice β σ) : c.dropForksDeep.headers ⊆ c.headers :=
  foldl_cutOff_sub _ c

theorem loop_sub (accept : σ → HeaderAnchored → β → Except String σ) (installAt : HeaderAnchored → σ) :
    ∀ (fuel : Nat) (c : NodeForkChoice β σ), (updateTip.loop accept installAt fuel c).headers ⊆ c.headers
  | 0, c => by rw [loop_zero]; exact dropForksDeep_sub c
  | fuel + 1, c => by
    have hX : ∀ (o : Option HeaderAnchored) (X : NodeForkChoice β σ), X.headers = c.headers →
        (updateTip.loop accept installAt fuel (match o with
          | some header => X.cutOff header
          | none => X)).headers ⊆ c.headers := by
      intro o X hX x hx
      have := loop_sub accept installAt fuel _ hx
      cases o with
      | some header => rw [← hX]; exact cutOff_sub X header this
      | none => rw [← hX]; exact this
    rw [loop_succ]
    split
    · exact dropForksDeep_sub c
    · split
      · exact dropForksDeep_sub c
      · split
        exact hX _ _ (reinstall_headers c installAt _).1

theorem updateTip_sub (c : NodeForkChoice β σ) (accept : σ → HeaderAnchored → β → Except String σ)
    (installAt : HeaderAnchored → σ) : (c.updateTip accept installAt).headers ⊆ c.headers := by
  show ((updateTip.loop accept installAt _ c).advanceBase accept).headers ⊆ c.headers
  rw [advanceBase_headers]
  exact loop_sub accept installAt _ c

theorem resync_headers (c : NodeForkChoice β σ) (installAt : HeaderAnchored → σ) :
    (c.resyncWhenBehindWindowStored installAt).headers = c.headers := by
  rw [resync_eq]
  split
  · split
    · split <;> rfl
    · rfl
  · rfl

theorem rollStep_sub (c : NodeForkChoice β σ) (H : HeaderAnchored) : (rollStep c H).headers ⊆ c.headers := by
  intro x hx
  have h := cutOff_sub _ H hx
  revert h
  split
  · split <;> exact id
  · exact id

theorem rollFold_sub : ∀ (Hs : List HeaderAnchored) (c : NodeForkChoice β σ), (Hs.foldl rollStep c).headers ⊆ c.headers
  | [], _ => fun _ h => h
  | H :: Hs, c => fun _ hx => rollStep_sub c H (rollFold_sub Hs (rollStep c H) hx)

theorem backOff_sub (n : NodeForkChoice β σ) (installAt : HeaderAnchored → σ) (hash : ByteArray) :
    (n.backOffRejected installAt hash).headers ⊆ n.headers := by
  rcases backOff_cases n installAt hash with ⟨he, _⟩ | ⟨H, _, _, _, ⟨_, he⟩ | ⟨_, _, he⟩ | ⟨_, _, he⟩⟩ <;> rw [he]
  · exact fun _ h => h
  all_goals exact cutOff_sub _ H

theorem insert_facts (n : NodeForkChoice β σ) (hash : ByteArray) (a : TXOutputTokenAnchor) :
    n.headers <+: (n.insertHeaderPlaceholder hash a).headers ∧
      (n.insertHeaderPlaceholder hash a).headers.length ≤ n.headers.length + 1 ∧
      ∀ x ∈ (n.insertHeaderPlaceholder hash a).headers, x ∉ n.headers → x.hashBlockBitcoin = hash := by
  unfold insertHeaderPlaceholder
  split
  · exact ⟨List.prefix_refl _, by omega, fun x hx hn => absurd hx hn⟩
  split
  · split
    · refine ⟨List.prefix_append _ _, by simp, fun x hx hn => ?_⟩
      rcases List.mem_append.mp hx with h | h
      · exact absurd h hn
      · simp at h
        rw [h]
    · exact ⟨List.prefix_refl _, by omega, fun x hx hn => absurd hx hn⟩
  · exact ⟨List.prefix_refl _, by omega, fun x hx hn => absurd hx hn⟩

theorem insertedNode_facts (n : NodeForkChoice β σ) (sha256 : ByteArray → ByteArray) (iDToken : ByteArray)
    (hash : ByteArray) (anchors : List TXOutputTokenAnchor) :
    n.headers <+: (insertedNode n sha256 iDToken hash anchors).headers ∧
      (insertedNode n sha256 iDToken hash anchors).headers.length ≤ n.headers.length + 1 ∧
      ∀ x ∈ (insertedNode n sha256 iDToken hash anchors).headers, x ∉ n.headers → x.hashBlockBitcoin = hash := by
  unfold insertedNode
  have hle := winners_le_one sha256 hash anchors iDToken
  generalize ((drawAnchorsWinner sha256 hash anchors).filter fun (anchor : TXOutputTokenAnchor) =>
    bytesEqual anchor.iDToken iDToken) = ws at hle ⊢
  match ws, hle with
  | [], _ => exact ⟨List.prefix_refl _, by simp, fun x hx hn => absurd hx hn⟩
  | [a], _ => exact insert_facts n hash a
  | _ :: _ :: _, h => simp at h

theorem lineage_step_eq {r : HeaderAnchored} {n n' : NodeForkChoice β σ} (ht : Tree r n) (ht' : Tree r n')
    (hsub : ∀ y ∈ n'.headers, y ∈ n.headers ∨ ∀ z ∈ n.headers, z.hash ≠ y.hash) :
    ∀ x, x ∈ n.headers → x ∈ n'.headers → n'.lineage x = n.lineage x := by
  apply lineage_induct n'
  · intro x h _ hx'
    cases hpx : x.hashPrevious with
    | none => rw [h, lineage_none (by simp [findPrevious, hpx])]
    | some z =>
      have ⟨p', hp', hph', hpe'⟩ := ht'.linked x hx' z hpx
      have hf : n'.findPrevious x = some p' := findPrevious_of_mem ht'.unique hp' (by rw [hpx, hph'])
      rw [lineage_some hf (by omega)] at h
      have h2 : n'.lineage p' ++ [x] = [] ++ [x] := h
      have h3 := (List.append_inj' h2 rfl).1
      have := mem_lineage_self n' p'
      rw [h3] at this
      simp at this
  · intro x p' hp hlt h ih hx hx'
    have ⟨hp'm, he⟩ := findPrevious_some hp
    have ⟨p, hpm, hph, _⟩ := ht.linked x hx p'.hash he
    have hp'n : p' ∈ n.headers := by
      rcases hsub p' hp'm with h1 | h1
      · exact h1
      · exact absurd hph (h1 p hpm)
    have hfn : n.findPrevious x = some p' := findPrevious_of_mem ht.unique hp'n he
    rw [h, lineage_some hfn hlt, ih hp'n hp'm]

theorem length_le_of_rel {α : Type} : ∀ (L : List α) (L' : List Nat) (R : α → Nat → Prop), L.Nodup →
    (∀ a ∈ L, ∃ b ∈ L', R a b) → (∀ a1 ∈ L, ∀ a2 ∈ L, ∀ b, R a1 b → R a2 b → a1 = a2) → L.length ≤ L'.length
  | [], _, _, _, _, _ => by simp
  | a :: L, L', R, hnd, hex, hinj => by
    rw [List.nodup_cons] at hnd
    have ⟨b, hb, hab⟩ := hex a (by simp)
    have hrec := length_le_of_rel L (L'.erase b) R hnd.2 (fun a' ha' => by
      have ⟨b', hb', hab'⟩ := hex a' (by simp [ha'])
      refine ⟨b', ?_, hab'⟩
      have hne : b' ≠ b := fun he => by
        subst he
        have := hinj a' (by simp [ha']) a (by simp) b' hab' hab
        rw [this] at ha'
        exact hnd.1 ha'
      exact (List.mem_erase_of_ne hne).mpr hb')
      (fun a1 h1 a2 h2 b' => hinj a1 (by simp [h1]) a2 (by simp [h2]) b')
    rw [List.length_erase_of_mem hb] at hrec
    have := List.length_pos_of_mem hb
    simp
    omega

theorem length_le_interval (L : List Nat) (a b : Nat) (hnd : L.Nodup) (h : ∀ x ∈ L, a < x ∧ x ≤ b) :
    L.length ≤ b - a := by
  have hs : L ⊆ List.range' (a + 1) (b - a) := fun x hx => by
    have := h x hx
    simp only [List.mem_range'_1]
    omega
  have := List.Nodup.length_le_of_subset hnd hs
  simpa using this

theorem count_filterMap_eq (f : Nat → Option Slot) (s : Slot) :
    ∀ l : List Nat, (l.filterMap f).count s = (l.filter fun (j : Nat) => decide (f j = some s)).length
  | [] => by simp
  | j :: l => by
    have ih := count_filterMap_eq f s l
    cases hf : f j with
    | none => simp [hf, ih]
    | some s' =>
      by_cases hs : s' = s
      · subst hs
        simp [hf, ih]
      · simp [hf, ih, hs]

theorem foldl_max_spec : ∀ (l : List HeaderAnchored) (a : Nat),
    a ≤ l.foldl (fun (m : Nat) (x : HeaderAnchored) => max m x.height) a ∧
      (∀ x ∈ l, x.height ≤ l.foldl (fun (m : Nat) (x : HeaderAnchored) => max m x.height) a) ∧
      (l.foldl (fun (m : Nat) (x : HeaderAnchored) => max m x.height) a = a ∨
        ∃ x ∈ l, x.height = l.foldl (fun (m : Nat) (x : HeaderAnchored) => max m x.height) a)
  | [], a => ⟨Nat.le_refl _, by simp, Or.inl rfl⟩
  | y :: l, a => by
    have ⟨h1, h2, h3⟩ := foldl_max_spec l (max a y.height)
    simp only [List.foldl_cons]
    refine ⟨by omega, fun x hx => ?_, ?_⟩
    · rcases List.mem_cons.mp hx with rfl | hx
      · omega
      · exact h2 x hx
    · rcases h3 with h | ⟨x, hx, hxe⟩
      · rw [h]
        by_cases hay : a ≤ y.height
        · exact Or.inr ⟨y, by simp, by omega⟩
        · exact Or.inl (by omega)
      · exact Or.inr ⟨x, by simp [hx], hxe⟩

theorem le_heightTallest {headers : List HeaderAnchored} {p : HeaderAnchored → Prop} {x : HeaderAnchored}
    (hx : x ∈ headers) (hp : p x) : x.height ≤ RaceSetting.heightTallest headers p := by
  unfold RaceSetting.heightTallest
  refine (foldl_max_spec _ 0).2.1 x ?_
  simp [hx, hp]

open Classical in
theorem heightTallest_spec (headers : List HeaderAnchored) (p : HeaderAnchored → Prop) :
    RaceSetting.heightTallest headers p = 0 ∨
      ∃ x ∈ headers, p x ∧ x.height = RaceSetting.heightTallest headers p := by
  unfold RaceSetting.heightTallest
  rcases (foldl_max_spec (headers.filter fun (x : HeaderAnchored) => decide (p x)) 0).2.2 with h | ⟨x, hx, hxe⟩
  · exact Or.inl h
  · simp only [List.mem_filter] at hx
    exact Or.inr ⟨x, hx.1, of_decide_eq_true hx.2, hxe⟩

theorem runRace_last (s : StateRace) : ∀ slots : List Slot,
    ∃ t ∈ runRace s slots, t.lead = s.lead + (slots.count .attacker : Int) - (slots.count .honest : Int) ∧
      t.countHonest = s.countHonest + slots.count .honest ∧ t.countAttacker = s.countAttacker + slots.count .attacker
  | [] => ⟨s, by simp [runRace], by simp, by simp, by simp⟩
  | slot :: slots => by
    have ⟨t, ht, h1, h2, h3⟩ := runRace_last (stepRace s slot) slots
    refine ⟨t, by simp [runRace, ht], ?_, ?_, ?_⟩ <;> cases slot <;> simp [stepRace] at h1 h2 h3 ⊢ <;> omega


theorem loop_end {r : HeaderAnchored} {accept : σ → HeaderAnchored → β → Except String σ} {installAt : HeaderAnchored → σ} :
    ∀ (fuel : Nat) (c : NodeForkChoice β σ), Tree r c → Validated c accept →
      ∃ cEnd, updateTip.loop accept installAt fuel c = cEnd.dropForksDeep ∧ Shrinks c cEnd ∧ Validated cEnd accept ∧
        ∀ x ∈ c.headers, x ∉ cEnd.headers → ∃ y ∈ c.lineage x, ∃ stateRejected block error,
          c.findBlock y = some block ∧ accept stateRejected y block = .error error
  | 0, c, _, hv => ⟨c, loop_zero accept installAt c, Shrinks.refl c, hv, fun _ hx hn => absurd hx hn⟩
  | fuel + 1, c, ht, hv => by
    by_cases hne : c.headers.filterMap (c.candidate installAt) = []
    · refine ⟨c, ?_, Shrinks.refl c, hv, fun _ hx hn => absurd hx hn⟩
      rw [loop_succ, hne]
      rfl
    · obtain ⟨_, c', _, _, _, heq, hs, hv', _, _, _, _, _, hrem⟩ := round (accept := accept) fuel ht hv hne
      have ⟨cEnd, he, hs2, hv2, hrem2⟩ := loop_end (installAt := installAt) fuel c' (hs.tree ht) hv'
      refine ⟨cEnd, heq.trans he, hs.trans hs2, hv2, fun x hx hn => ?_⟩
      by_cases hx' : x ∈ c'.headers
      · have ⟨y, hy, s, b, e, hb, ha⟩ := hrem2 x hx' hn
        have hym : y ∈ c'.headers := lineage_sub c' x hx' y hy
        refine ⟨y, by rw [← hs.lineage ht x hx']; exact hy, s, b, e, by rw [← hs.blocks y hym]; exact hb, ha⟩
      · exact hrem x hx hx'

theorem foldl_cutOff_keeps {r : HeaderAnchored} {c : NodeForkChoice β σ} (ht : Tree r c) {x : HeaderAnchored} :
    ∀ (roots : List HeaderAnchored) (d : NodeForkChoice β σ), Shrinks c d → x ∈ d.headers →
      (∀ R ∈ roots, ∀ a ∈ c.lineage x, a.hash ≠ R.hash) → x ∈ (roots.foldl cutOff d).headers
  | [], _, _, hx, _ => hx
  | R :: roots, d, hs, hx, hR => by
    have htd := hs.tree ht
    have hk : x ∈ (d.cutOff R).headers :=
      cutOff_keeps htd R hx (fun a ha => by rw [hs.lineage ht x hx] at ha; exact hR R (by simp) a ha)
    exact foldl_cutOff_keeps ht roots (d.cutOff R) (hs.trans (shrinks_cutOff htd R)) hk (fun R' h => hR R' (by simp [h]))

theorem drop_keeps {hs : List ByteArray} {r : HeaderAnchored} {accept : σ → HeaderAnchored → β → Except String σ}
    {c : NodeForkChoice β σ} (ht : Tree r c) (hRootHeight : r.height = 0) (hv : Validated c accept)
    {x : HeaderAnchored} (hx : x ∈ c.headers) (hh : IsHonest hs c x)
    (hdeep : ∃ G ∈ c.dropForksDeep.lineage c.dropForksDeep.tip, IsHonest hs c.dropForksDeep G ∧
      c.dropForksDeep.tip.height ≤ G.height + 2048) :
    x ∈ c.dropForksDeep.headers := by
  have ⟨hsD, htipD, _, _, _, _, _⟩ := dropForksDeep_spec ht hv
  have htip := hv.1
  have hd : c.dropForksDeep = (c.headers.filter fun (header : HeaderAnchored) =>
      !c.isAncestorOfTip header &&
        match c.findPrevious header with
        | some previous => c.isAncestorOfTip previous && previous.height < c.getHeightBlockStoredOldest
        | none => false).foldl cutOff c := rfl
  have ⟨G, hG, hGh, hGt⟩ := hdeep
  have htipDm : c.dropForksDeep.tip ∈ c.dropForksDeep.headers := (dropForksDeep_spec ht hv).2.2.2.2.2.1.1
  rw [htipD] at hG hGt htipDm
  have hGm : G ∈ c.dropForksDeep.headers := lineage_sub _ _ htipDm G hG
  rw [hsD.lineage ht _ htipDm] at hG
  have hGc : G ∈ c.headers := hsD.sub.subset hGm
  have hGhc : IsHonest hs c G := by unfold IsHonest at hGh ⊢; rw [← hsD.lineage ht G hGm]; exact hGh
  rw [hd]
  refine foldl_cutOff_keeps ht _ c (Shrinks.refl c) hx fun R hR a ha hah => ?_
  have hRm := (List.mem_filter.mp hR).1
  have hRf := (List.mem_filter.mp hR).2
  have ham : a ∈ c.headers := lineage_sub c x hx a ha
  have haR := eq_of_hash_eq ht.unique ham hRm hah
  subst haR
  have hRh : IsHonest hs c a := honest_of_mem_lineage hh ha
  cases hfp : c.findPrevious a with
  | none => simp [hfp] at hRf
  | some F =>
    simp only [hfp, Bool.and_eq_true, Bool.not_eq_true', decide_eq_true_eq] at hRf
    obtain ⟨hnot, hFanc, hFlt⟩ := hRf
    have hFm := (findPrevious_some hfp).1
    have hFh := ht.previous ham hfp
    have hGle : G.height ≤ F.height := by
      refine Classical.byContradiction fun hgt => ?_
      have ⟨hlG, hpG⟩ := lineage_positions ht hRootHeight G hGc
      have hpos := hpG a.height (by omega)
      cases hz : (c.lineage G)[a.height]? with
      | none => rw [hz] at hpos; cases hpos
      | some z =>
        have hzh := honest_hash hGhc hz
        have hah' := honest_hash hRh (lineage_getElem_self ht hRootHeight ham)
        rw [hzh] at hah'
        simp only [Option.some.injEq] at hah'
        have hzm : z ∈ c.headers := lineage_sub c G hGc z (List.mem_of_getElem? hz)
        have hza := eq_of_hash_eq ht.unique hzm ham hah'
        have hzl : z ∈ c.lineage c.tip := by
          obtain ⟨A, B, hAB⟩ := List.append_of_mem hG
          have := lineage_prefix c c.tip A G B hAB
          rw [hAB]
          have hzG : z ∈ A ++ [G] := by rw [← this]; exact List.mem_of_getElem? hz
          simp only [List.mem_append, List.mem_cons] at hzG ⊢
          rcases hzG with h | h | h
          · exact Or.inl h
          · exact Or.inr (Or.inl h)
          · simp at h
        have := (isAncestorOfTip_iff ht htip a).mpr ⟨z, hzl, by rw [hza]⟩
        rw [hnot] at this
        cases this
    have hc : COUNT_MAX_BLOCKS_STORED = 2054 := rfl
    unfold getHeightBlockStoredOldest at hFlt
    omega

theorem updateTip_keeps {hs : List ByteArray} {r : HeaderAnchored} {accept : σ → HeaderAnchored → β → Except String σ}
    {installAt : HeaderAnchored → σ} {c : NodeForkChoice β σ} (ht : Tree r c) (hRootHeight : r.height = 0)
    (hv : Validated c accept)
    (hAccept : ∀ (state : σ) (header : HeaderAnchored) (block : β), header.hash ∈ hs →
      ∃ stateNext, accept state header block = .ok stateNext)
    {x : HeaderAnchored} (hx : x ∈ c.headers) (hh : IsHonest hs c x)
    (hdeep : ∃ G ∈ (c.updateTip accept installAt).lineage (c.updateTip accept installAt).tip,
      IsHonest hs (c.updateTip accept installAt) G ∧ (c.updateTip accept installAt).tip.height ≤ G.height + 2048) :
    x ∈ (c.updateTip accept installAt).headers := by
  obtain ⟨cEnd, he, hsE, hvE, hrem⟩ := loop_end (accept := accept) (installAt := installAt)
    ((c.headers.length + 1) * (c.headers.length + 1)) c ht hv
  have hupd : c.updateTip accept installAt = cEnd.dropForksDeep.advanceBase accept := by
    show (updateTip.loop accept installAt ((c.headers.length + 1) * (c.headers.length + 1)) c).advanceBase accept = _
    rw [he]
  have hxE : x ∈ cEnd.headers := Classical.byContradiction fun hn => by
    have ⟨y, hy, s, b, e, _, ha⟩ := hrem x hx hn
    have ⟨s', hok⟩ := hAccept s y b (honest_hash_mem hh hy)
    rw [hok] at ha
    cases ha
  have hlA := lineage_headers (advanceBase_headers cEnd.dropForksDeep accept)
  rw [hupd] at hdeep ⊢
  rw [advanceBase_tip] at hdeep
  rw [advanceBase_headers]
  unfold IsHonest at hdeep
  simp only [hlA] at hdeep
  have htE := hsE.tree ht
  have hhE : IsHonest hs cEnd x := by unfold IsHonest at hh ⊢; rw [hsE.lineage ht x hxE]; exact hh
  exact drop_keeps htE hRootHeight hvE hxE hhE hdeep

theorem rollFold_keeps {r : HeaderAnchored} {sha256 : ByteArray → ByteArray} {iDToken : ByteArray}
    {accept : σ → HeaderAnchored → β → Except String σ} {ys : List (ByteArray × List TXOutputTokenAnchor)}
    {hash : ByteArray} {anchors : List TXOutputTokenAnchor} {m : Nat} {n0 : NodeForkChoice β σ}
    (hRoot : r.hashPrevious = none) (hu0 : (n0.headers.map HeaderAnchored.hash).Nodup) (hm : m ≤ ys.length + 6)
    {x : HeaderAnchored} {i : Nat} (hi : IndexOf (ys ++ [(hash, anchors)]) x.hashBlockBitcoin i) (hil : i < ys.length) :
    ∀ (Hs : List HeaderAnchored) (c : NodeForkChoice β σ), (∀ H ∈ Hs, H ∈ n0.headers ∧ H.hashBlockBitcoin = hash) →
      Tree r c → Anchoring r sha256 iDToken (ys ++ [(hash, anchors)]) m c → Validated c accept →
      c.headers.Sublist n0.headers → x ∈ c.headers → x ∈ (Hs.foldl rollStep c).headers
  | [], _, _, _, _, _, _, hx => hx
  | H :: Hs, c, hHs, ht, ha, hv, hsub, hx => by
    have ⟨hH, hHb⟩ := hHs H (by simp)
    have hHr : H ≠ r := by
      intro he
      subst he
      exact ha.rootOff (hash, anchors) (List.mem_append_right _ (by simp)) hHb.symm
    have hkeep : ∀ c' : NodeForkChoice β σ, c'.headers = c.headers → c'.base = c.base → x ∈ (c'.cutOff H).headers := by
      intro c' hh hb
      have ht' : Tree r c' := ht.of_headers hh
      have ha' : Anchoring r sha256 iDToken (ys ++ [(hash, anchors)]) m c' := ha.of_headers hh hb
      have hx' : x ∈ c'.headers := by rw [hh]; exact hx
      refine cutOff_keeps ht' H hx' fun a hal hah => ?_
      have ham : a ∈ c'.headers := lineage_sub c' x hx' a hal
      have haH := eq_of_hash_eq hu0 (hsub.subset (hh ▸ ham)) hH hah
      subst haH
      have ⟨i', j', hi', hj', _⟩ := lineage_index hRoot ht' ha' x hx' a hal hHr
      have h1 := hi'.unique ha'.distinct hi
      have h2 := hj'.unique ha'.distinct (by rw [hHb]; exact indexOf_top ys (hash, anchors))
      omega
    have hstep : x ∈ (rollStep c H).headers := by
      unfold rollStep
      split
      · split
        · exact hkeep _ rfl rfl
        · exact hkeep _ rfl rfl
      · exact hkeep _ rfl rfl
    have ⟨t1, a1, v1, s1, _, _, _⟩ := rollStep_spec hRoot hu0 hm ht ha hv hsub hH hHb
    exact rollFold_keeps hRoot hu0 hm hi hil Hs (rollStep c H) (fun H' h => hHs H' (by simp [h])) t1 a1 v1
      (s1.trans hsub) hstep


theorem isBitcoinStack_prefix {h : ByteArray} {l1 l2 : List (EventForkChoice β)} (hv : IsBitcoinStack h (l1 ++ l2)) :
    IsBitcoinStack h l1 := fun b ev a he => hv b ev (a ++ l2) (by rw [he]; simp)

theorem stackOriginNext_fst {o : List (ByteArray × Option Nat)} {s : List (ByteArray × List TXOutputTokenAnchor)}
    (h : o.map Prod.fst = s.map Prod.fst) (origin : Option Nat) (e : EventForkChoice β) :
    (stackOriginNext o origin e).map Prod.fst = (stackNext s e).map Prod.fst := by
  cases e <;> simp [stackOriginNext, stackNext, h, List.map_dropLast]

theorem foldl_origins_fst : ∀ (events : List (EventForkChoice β)) (o : List (ByteArray × Option Nat))
    (h : List (ByteArray × List TXOutputTokenAnchor) × Nat), o.map Prod.fst = h.1.map Prod.fst →
    (events.foldl (fun (o : List (ByteArray × Option Nat)) (e : EventForkChoice β) => stackOriginNext o none e) o).map Prod.fst =
      (events.foldl (fun (history : List (ByteArray × List TXOutputTokenAnchor) × Nat) (event : EventForkChoice β) =>
        (stackNext history.1 event, max history.2 (stackNext history.1 event).length)) h).1.map Prod.fst
  | [], _, _, hh => hh
  | e :: events, _, _, hh => foldl_origins_fst events _ _ (stackOriginNext_fst hh none e)

theorem foldl_origins_none : ∀ (events : List (EventForkChoice β)) (o : List (ByteArray × Option Nat)),
    (∀ entry ∈ o, entry.2 = none) →
    ∀ entry ∈ events.foldl (fun (o : List (ByteArray × Option Nat)) (e : EventForkChoice β) => stackOriginNext o none e) o,
      entry.2 = none
  | [], _, h => h
  | e :: events, o, h => foldl_origins_none events _ (by
      intro entry he
      cases e with
      | blockBitcoin hash anchors =>
        simp only [stackOriginNext, List.mem_append, List.mem_singleton] at he
        rcases he with he | he
        · exact h entry he
        · rw [he]
      | rollBackBlockBitcoin hash => exact h entry ((List.dropLast_sublist _).subset he)
      | blockBToken hash block => exact h entry he
      | blockBTokenRejected hash => exact h entry he)

namespace RaceSetting

variable (S : RaceSetting β σ)

theorem node_succ {k : Nat} {e : EventForkChoice β} (he : S.eventsRace[k]? = some e) :
    S.node (k + 1) = (S.node k).handle S.sha256 S.iDToken S.accept S.installAt e := by
  simp only [node, run, List.take_add_one, he, Option.toList_some, ← List.append_assoc, List.foldl_append,
    List.foldl_cons, List.foldl_nil]

theorem history_succ {k : Nat} {e : EventForkChoice β} (he : S.eventsRace[k]? = some e) :
    S.history (k + 1) = (stackNext (S.history k).1 e, max (S.history k).2 (stackNext (S.history k).1 e).length) := by
  simp only [history, historyBitcoin, List.take_add_one, he, Option.toList_some, ← List.append_assoc, List.foldl_append,
    List.foldl_cons, List.foldl_nil]

theorem node_none {k : Nat} (he : S.eventsRace[k]? = none) : S.node (k + 1) = S.node k := by
  simp only [node, List.take_add_one, he, Option.toList_none, List.append_nil]

theorem history_none {k : Nat} (he : S.eventsRace[k]? = none) : S.history (k + 1) = S.history k := by
  simp only [history, List.take_add_one, he, Option.toList_none, List.append_nil]

theorem origins_succ {k : Nat} {e : EventForkChoice β} (he : S.eventsRace[k]? = some e) :
    S.origins (k + 1) = stackOriginNext (S.origins k) (some k) e := by
  show (match S.eventsRace[k]? with
    | some e => stackOriginNext (S.origins k) (some k) e
    | none => S.origins k) = _
  rw [he]

theorem origins_none {k : Nat} (he : S.eventsRace[k]? = none) : S.origins (k + 1) = S.origins k := by
  show (match S.eventsRace[k]? with
    | some e => stackOriginNext (S.origins k) (some k) e
    | none => S.origins k) = _
  rw [he]

theorem inv_at (hRoot : S.headerRoot.hashPrevious = none)
    (hEvents : IsBitcoinStack S.headerRoot.hashBlockBitcoin (S.eventsBefore ++ S.eventsRace)) (k : Nat) :
    Inv S.headerRoot S.sha256 S.iDToken S.accept S.installAt (S.history k).1 (S.history k).2 (S.node k) := by
  have hpre : IsBitcoinStack S.headerRoot.hashBlockBitcoin (S.eventsBefore ++ S.eventsRace.take k) := by
    have : S.eventsBefore ++ S.eventsRace = (S.eventsBefore ++ S.eventsRace.take k) ++ S.eventsRace.drop k := by
      rw [List.append_assoc, List.take_append_drop]
    rw [this] at hEvents
    exact isBitcoinStack_prefix hEvents
  exact inv_run hRoot _ hpre

theorem valid_at (hEvents : IsBitcoinStack S.headerRoot.hashBlockBitcoin (S.eventsBefore ++ S.eventsRace))
    {k : Nat} {e : EventForkChoice β} (he : S.eventsRace[k]? = some e) :
    IsEventValid S.headerRoot.hashBlockBitcoin (S.history k).1 (S.history k).2 e := by
  obtain ⟨hk, hke⟩ := List.getElem?_eq_some_iff.mp he
  have hsplit : S.eventsBefore ++ S.eventsRace = (S.eventsBefore ++ S.eventsRace.take k) ++ e :: S.eventsRace.drop (k + 1) := by
    rw [List.append_assoc, ← hke, ← List.drop_eq_getElem_cons hk, List.take_append_drop]
  exact hEvents _ e _ hsplit

theorem origins_fst : ∀ k, (S.origins k).map Prod.fst = (S.history k).1.map Prod.fst
  | 0 => by
    show (S.eventsBefore.foldl _ []).map Prod.fst = (historyBitcoin (S.eventsBefore ++ [])).1.map Prod.fst
    rw [List.append_nil]
    exact foldl_origins_fst S.eventsBefore [] ([], 0) rfl
  | k + 1 => by
    cases he : S.eventsRace[k]? with
    | none => rw [S.origins_none he, S.history_none he]; exact origins_fst k
    | some e =>
      rw [S.origins_succ he, S.history_succ he]
      exact stackOriginNext_fst (origins_fst k) (some k) e

theorem origins_length (k : Nat) : (S.origins k).length = (S.history k).1.length := by
  have := congrArg List.length (S.origins_fst k)
  simpa using this

theorem origins_lt : ∀ (k : Nat), ∀ entry ∈ S.origins k, ∀ j, entry.2 = some j → j < k
  | 0 => fun entry he j hj => by
    have := foldl_origins_none S.eventsBefore [] (by simp) entry he
    rw [this] at hj
    cases hj
  | k + 1 => fun entry he j hj => by
    cases hk : S.eventsRace[k]? with
    | none =>
      rw [S.origins_none hk] at he
      have := origins_lt k entry he j hj
      omega
    | some e =>
      rw [S.origins_succ hk] at he
      cases e with
      | blockBitcoin hash anchors =>
        simp only [stackOriginNext, List.mem_append, List.mem_singleton] at he
        rcases he with he | he
        · have := origins_lt k entry he j hj
          omega
        · rw [he] at hj
          simp at hj
          omega
      | rollBackBlockBitcoin hash =>
        have := origins_lt k entry ((List.dropLast_sublist _).subset he) j hj
        omega
      | blockBToken hash block =>
        have := origins_lt k entry he j hj
        omega
      | blockBTokenRejected hash =>
        have := origins_lt k entry he j hj
        omega

theorem origins_stable {i j k' : Nat} {h : ByteArray} (hjk : j < k') :
    ∀ k, k' ≤ k → (S.origins k)[i]? = some (h, some j) → (S.origins k')[i]? = some (h, some j)
  | 0, hk, _ => by omega
  | k + 1, hk, hi => by
    rcases Nat.lt_or_ge k' (k + 1) with hlt | hge
    · refine origins_stable hjk k (by omega) ?_
      cases he : S.eventsRace[k]? with
      | none => rw [S.origins_none he] at hi; exact hi
      | some e =>
        rw [S.origins_succ he] at hi
        cases e with
        | blockBitcoin hash anchors =>
          simp only [stackOriginNext] at hi
          rcases Nat.lt_or_ge i (S.origins k).length with h1 | h1
          · rw [List.getElem?_append_left h1] at hi
            exact hi
          · rw [List.getElem?_append_right h1] at hi
            rcases Nat.lt_or_ge (i - (S.origins k).length) 1 with h2 | h2
            · rw [show i - (S.origins k).length = 0 by omega] at hi
              simp at hi
              omega
            · rw [List.getElem?_eq_none (by simpa using h2)] at hi
              cases hi
        | rollBackBlockBitcoin hash =>
          simp only [stackOriginNext, List.getElem?_dropLast] at hi
          split at hi
          · exact hi
          · cases hi
        | blockBToken hash block => exact hi
        | blockBTokenRejected hash => exact hi
    · have : k' = k + 1 := by omega
      subst this
      exact hi

theorem origins_pushed {i j : Nat} {h : ByteArray} (hi : (S.origins (j + 1))[i]? = some (h, some j)) :
    ∃ anchors, S.eventsRace[j]? = some (.blockBitcoin h anchors) ∧ i = (S.origins j).length := by
  have hno : ∀ entry ∈ S.origins j, entry.2 ≠ some j := fun entry he hj => by
    have := S.origins_lt j entry he j hj
    omega
  cases he : S.eventsRace[j]? with
  | none =>
    rw [S.origins_none he] at hi
    exact absurd rfl (hno _ (List.mem_of_getElem? hi))
  | some e =>
    rw [S.origins_succ he] at hi
    cases e with
    | blockBitcoin hash anchors =>
      simp only [stackOriginNext] at hi
      rcases Nat.lt_or_ge i (S.origins j).length with h1 | h1
      · rw [List.getElem?_append_left h1] at hi
        exact absurd rfl (hno _ (List.mem_of_getElem? hi))
      · rw [List.getElem?_append_right h1] at hi
        rcases Nat.lt_or_ge (i - (S.origins j).length) 1 with h2 | h2
        · rw [show i - (S.origins j).length = 0 by omega] at hi
          simp at hi
          refine ⟨anchors, by rw [hi], by omega⟩
        · rw [List.getElem?_eq_none (by simpa using h2)] at hi
          cases hi
    | rollBackBlockBitcoin hash =>
      simp only [stackOriginNext] at hi
      exact absurd rfl (hno _ ((List.dropLast_sublist _).subset (List.mem_of_getElem? hi)))
    | blockBToken hash block =>
      simp only [stackOriginNext] at hi
      exact absurd rfl (hno _ (List.mem_of_getElem? hi))
    | blockBTokenRejected hash =>
      simp only [stackOriginNext] at hi
      exact absurd rfl (hno _ (List.mem_of_getElem? hi))

end RaceSetting


namespace RaceSetting

variable (S : RaceSetting β σ)

theorem inserted_good (hRoot : S.headerRoot.hashPrevious = none)
    (hEvents : IsBitcoinStack S.headerRoot.hashBlockBitcoin (S.eventsBefore ++ S.eventsRace))
    {k : Nat} {hash : ByteArray} {anchors : List TXOutputTokenAnchor}
    (he : S.eventsRace[k]? = some (.blockBitcoin hash anchors)) :
    Tree S.headerRoot (S.inserted k hash anchors) ∧ Validated (S.inserted k hash anchors) S.accept ∧
      Anchoring S.headerRoot S.sha256 S.iDToken (S.history (k + 1)).1 (S.history (k + 1)).2 (S.inserted k hash anchors) ∧
      Known (S.inserted k hash anchors) ∧
      (S.inserted k hash anchors).headers = (S.node k).headers ++ S.headersNew k hash anchors ∧
      (S.headersNew k hash anchors).length ≤ 1 ∧
      (∀ y ∈ S.headersNew k hash anchors, y.hashBlockBitcoin = hash ∧ y ∉ (S.node k).headers ∧
        ∀ z ∈ (S.node k).headers, z.hash ≠ y.hash) := by
  have hi := S.inv_at hRoot hEvents k
  have hv := S.valid_at hEvents he
  have ⟨h1, h2, h3, _, _, _, _, _, _⟩ := inserted_spec (accept := S.accept) (anchors := anchors) hi.tree hi.anchoring
    hi.validated hv.2 hv.1
    ((drawAnchorsWinner S.sha256 hash anchors).filter fun (anchor : TXOutputTokenAnchor) => bytesEqual anchor.iDToken S.iDToken)
    (winners_le_one S.sha256 hash anchors S.iDToken)
    (fun a ha => by
      simp only [List.mem_filter, bytesEqual_eq, decide_eq_true_eq] at ha
      exact ha)
  have hk := inserted_known (hash := hash)
    ((drawAnchorsWinner S.sha256 hash anchors).filter fun (anchor : TXOutputTokenAnchor) => bytesEqual anchor.iDToken S.iDToken)
    (S.node k) hi.known
  have ⟨hpre, hlen, hhbb⟩ := insertedNode_facts (S.node k) S.sha256 S.iDToken hash anchors
  have hdec : (S.inserted k hash anchors).headers = (S.node k).headers ++ S.headersNew k hash anchors :=
    (List.prefix_iff_eq_append.mp hpre).symm
  have hhist : S.history (k + 1) = ((S.history k).1 ++ [(hash, anchors)],
      max (S.history k).2 ((S.history k).1 ++ [(hash, anchors)]).length) := by
    rw [S.history_succ he]
    rfl
  have hu : ((S.inserted k hash anchors).headers.map HeaderAnchored.hash).Nodup := h1.unique
  rw [hdec, List.map_append, List.nodup_append] at hu
  refine ⟨h1, h3, by rw [hhist]; exact h2, hk, hdec, ?_, fun y hy => ?_⟩
  · have := congrArg List.length hdec
    simp only [List.length_append] at this
    have hlen' : (S.inserted k hash anchors).headers.length ≤ (S.node k).headers.length + 1 := hlen
    omega
  · have hyi : y ∈ (S.inserted k hash anchors).headers := by rw [hdec]; exact List.mem_append_right _ hy
    have hyn : y ∉ (S.node k).headers := by
      intro hyn
      exact hu.2.2 y.hash (List.mem_map_of_mem hyn) y.hash (List.mem_map_of_mem hy) rfl
    refine ⟨hhbb y hyi hyn, hyn, fun z hz hzy => ?_⟩
    exact hu.2.2 z.hash (List.mem_map_of_mem hz) y.hash (List.mem_map_of_mem hy) hzy

theorem node_blockBitcoin {k : Nat} {hash : ByteArray} {anchors : List TXOutputTokenAnchor}
    (he : S.eventsRace[k]? = some (.blockBitcoin hash anchors)) :
    S.node (k + 1) = ((S.inserted k hash anchors).resyncWhenBehindWindowStored S.installAt).updateTip S.accept S.installAt := by
  rw [S.node_succ he]
  rfl

theorem step_sub {k : Nat} {e : EventForkChoice β} (he : S.eventsRace[k]? = some e) :
    ∀ y ∈ (S.node (k + 1)).headers, y ∈ (S.node k).headers ∨
      ∃ hash anchors, e = .blockBitcoin hash anchors ∧ y ∈ S.headersNew k hash anchors := by
  intro y hy
  cases e with
  | blockBitcoin hash anchors =>
    rw [S.node_blockBitcoin he] at hy
    have hy1 := updateTip_sub _ _ _ hy
    rw [resync_headers] at hy1
    have ⟨hpre, _, _⟩ := insertedNode_facts (S.node k) S.sha256 S.iDToken hash anchors
    have hdec : (S.inserted k hash anchors).headers = (S.node k).headers ++ S.headersNew k hash anchors :=
      (List.prefix_iff_eq_append.mp hpre).symm
    have hy2 : y ∈ (S.inserted k hash anchors).headers := hy1
    rw [hdec] at hy2
    rcases List.mem_append.mp hy2 with h | h
    · exact Or.inl h
    · exact Or.inr ⟨hash, anchors, rfl, h⟩
  | rollBackBlockBitcoin hash =>
    rw [S.node_succ he] at hy
    left
    exact rollFold_sub _ _ (updateTip_sub _ _ _ hy)
  | blockBToken hash block =>
    rw [S.node_succ he] at hy
    left
    cases hf : (S.node k).findHeader hash with
    | none => simp only [handle, hf] at hy; exact hy
    | some _ =>
      cases hb : (S.node k).blocks.any fun (entry : ByteArray × β) => bytesEqual entry.1 hash with
      | true => simp only [handle, hf, hb] at hy; exact hy
      | false => simp only [handle, hf, hb] at hy; exact updateTip_sub ({ S.node k with blocks := (S.node k).blocks ++ [(hash, block)] } : NodeForkChoice β σ) _ _ hy
  | blockBTokenRejected hash =>
    rw [S.node_succ he] at hy
    left
    exact backOff_sub _ _ _ (updateTip_sub _ _ _ hy)

theorem lineage_succ (hRoot : S.headerRoot.hashPrevious = none)
    (hEvents : IsBitcoinStack S.headerRoot.hashBlockBitcoin (S.eventsBefore ++ S.eventsRace))
    {k : Nat} {e : EventForkChoice β} (he : S.eventsRace[k]? = some e) {x : HeaderAnchored}
    (hx : x ∈ (S.node k).headers) (hx' : x ∈ (S.node (k + 1)).headers) :
    (S.node (k + 1)).lineage x = (S.node k).lineage x := by
  refine lineage_step_eq (S.inv_at hRoot hEvents k).tree (S.inv_at hRoot hEvents (k + 1)).tree (fun y hy => ?_) x hx hx'
  rcases S.step_sub he y hy with h | ⟨hash, anchors, rfl, h⟩
  · exact Or.inl h
  · exact Or.inr ((S.inserted_good hRoot hEvents he).2.2.2.2.2.2 y h).2.2

theorem lineage_succ_inserted (hRoot : S.headerRoot.hashPrevious = none)
    (hEvents : IsBitcoinStack S.headerRoot.hashBlockBitcoin (S.eventsBefore ++ S.eventsRace))
    {k : Nat} {hash : ByteArray} {anchors : List TXOutputTokenAnchor}
    (he : S.eventsRace[k]? = some (.blockBitcoin hash anchors)) {x : HeaderAnchored}
    (hx : x ∈ (S.inserted k hash anchors).headers) (hx' : x ∈ (S.node (k + 1)).headers) :
    (S.node (k + 1)).lineage x = (S.inserted k hash anchors).lineage x := by
  refine lineage_step_eq (S.inserted_good hRoot hEvents he).1 (S.inv_at hRoot hEvents (k + 1)).tree
    (fun y hy => Or.inl ?_) x hx hx'
  rw [S.node_blockBitcoin he] at hy
  have := updateTip_sub _ _ _ hy
  rw [resync_headers] at this
  exact this

theorem keep_inserted (hRoot : S.headerRoot.hashPrevious = none) (hRootHeight : S.headerRoot.height = 0)
    (hEvents : IsBitcoinStack S.headerRoot.hashBlockBitcoin (S.eventsBefore ++ S.eventsRace))
    (hAccept : ∀ (state : σ) (header : HeaderAnchored) (block : β), header.hash ∈ S.hashesHonest →
      ∃ stateNext, S.accept state header block = .ok stateNext)
    {k : Nat} {hash : ByteArray} {anchors : List TXOutputTokenAnchor}
    (he : S.eventsRace[k]? = some (.blockBitcoin hash anchors))
    (hDeep : ∃ G ∈ (S.node (k + 1)).lineage (S.node (k + 1)).tip, IsHonest S.hashesHonest (S.node (k + 1)) G ∧
      (S.node (k + 1)).tip.height ≤ G.height + 2048)
    {x : HeaderAnchored} (hx : x ∈ (S.inserted k hash anchors).headers)
    (hh : IsHonest S.hashesHonest (S.inserted k hash anchors) x) : x ∈ (S.node (k + 1)).headers := by
  have ⟨h1, h3, h2, hk, _⟩ := S.inserted_good hRoot hEvents he
  have ⟨g1, _, g3⟩ := resync_spec (accept := S.accept) S.installAt hRoot h1 h2 h3
  rw [S.node_blockBitcoin he] at hDeep ⊢
  have hxc : x ∈ ((S.inserted k hash anchors).resyncWhenBehindWindowStored S.installAt).headers := by
    rw [resync_headers]; exact hx
  have hhc : IsHonest S.hashesHonest ((S.inserted k hash anchors).resyncWhenBehindWindowStored S.installAt) x := by
    unfold IsHonest at hh ⊢
    rw [lineage_headers (resync_headers _ _)]
    exact hh
  exact updateTip_keeps g1 hRootHeight g3 hAccept hxc hhc hDeep

theorem keep_old (hRoot : S.headerRoot.hashPrevious = none) (hRootHeight : S.headerRoot.height = 0)
    (hEvents : IsBitcoinStack S.headerRoot.hashBlockBitcoin (S.eventsBefore ++ S.eventsRace))
    (hAccept : ∀ (state : σ) (header : HeaderAnchored) (block : β), header.hash ∈ S.hashesHonest →
      ∃ stateNext, S.accept state header block = .ok stateNext)
    (hRejected : ∀ hash, EventForkChoice.blockBTokenRejected hash ∈ S.eventsBefore ++ S.eventsRace → hash ∉ S.hashesHonest)
    {k : Nat} {e : EventForkChoice β} (he : S.eventsRace[k]? = some e)
    (hDeep : ∃ G ∈ (S.node (k + 1)).lineage (S.node (k + 1)).tip, IsHonest S.hashesHonest (S.node (k + 1)) G ∧
      (S.node (k + 1)).tip.height ≤ G.height + 2048)
    {x : HeaderAnchored} (hx : x ∈ (S.node k).headers) (hh : IsHonest S.hashesHonest (S.node k) x)
    {i : Nat} (hi : IndexOf (S.history k).1 x.hashBlockBitcoin i) (hil : i < (S.history (k + 1)).1.length) :
    x ∈ (S.node (k + 1)).headers := by
  have hI := S.inv_at hRoot hEvents k
  cases e with
  | blockBitcoin hash anchors =>
    have ⟨h1, _, _, _, hdec, _⟩ := S.inserted_good hRoot hEvents he
    have hxi : x ∈ (S.inserted k hash anchors).headers := by rw [hdec]; exact List.mem_append_left _ hx
    refine S.keep_inserted hRoot hRootHeight hEvents hAccept he hDeep hxi ?_
    unfold IsHonest at hh ⊢
    rw [lineage_step_eq hI.tree h1 (fun y hy => by
      rw [hdec] at hy
      rcases List.mem_append.mp hy with h | h
      · exact Or.inl h
      · exact Or.inr ((S.inserted_good hRoot hEvents he).2.2.2.2.2.2 y h).2.2) x hx hxi]
    exact hh
  | rollBackBlockBitcoin hash =>
    have hv := S.valid_at hEvents he
    obtain ⟨anchors, hlast, hm⟩ := hv
    obtain ⟨ys, hys⟩ := List.getLast?_eq_some_iff.mp hlast
    have hhist := S.history_succ he
    have hlen : (S.history (k + 1)).1 = ys := by
      rw [hhist]
      simp [stackNext, hys]
    rw [hlen] at hil
    have ha := hI.anchoring
    rw [hys] at ha hi
    have hle := ha.lengthLe
    simp only [List.length_append, List.length_cons, List.length_nil] at hle
    rw [hys] at hm
    simp only [List.length_append, List.length_cons, List.length_nil] at hm
    have hm' : (S.history k).2 ≤ ys.length + 6 := by omega
    let Hs := (S.node k).headers.filter fun (header : HeaderAnchored) => bytesEqual header.hashBlockBitcoin hash
    have hHs : ∀ H ∈ Hs, H ∈ (S.node k).headers ∧ H.hashBlockBitcoin = hash := fun H hH => by
      simp only [Hs, List.mem_filter, bytesEqual_eq, decide_eq_true_eq] at hH
      exact hH
    have hxr := rollFold_keeps (accept := S.accept) hRoot hI.tree.unique hm' hi hil Hs (S.node k) hHs hI.tree ha
      hI.validated (List.Sublist.refl _) hx
    have ⟨t, _, v, s, _, _, _⟩ := rollFold_spec (accept := S.accept) (anchors := anchors) hRoot hI.tree.unique hm' Hs
      (S.node k) hHs hI.tree ha hI.validated (List.Sublist.refl _)
    have hnode : S.node (k + 1) = (Hs.foldl rollStep (S.node k)).updateTip S.accept S.installAt := by
      rw [S.node_succ he]
      rfl
    rw [hnode] at hDeep ⊢
    refine updateTip_keeps t hRootHeight v hAccept hxr ?_ hDeep
    unfold IsHonest at hh ⊢
    rw [lineage_step_eq hI.tree t (fun y hy => Or.inl (s.subset hy)) x hx hxr]
    exact hh
  | blockBToken hash block =>
    rw [S.node_succ he] at hDeep ⊢
    cases hf : (S.node k).findHeader hash with
    | none => simp only [handle, hf]; exact hx
    | some _ =>
    cases hb : (S.node k).blocks.any fun (entry : ByteArray × β) => bytesEqual entry.1 hash with
    | true => simp only [handle, hf, hb]; exact hx
    | false =>
      simp only [handle, hf, hb] at hDeep ⊢
      let c : NodeForkChoice β σ := { S.node k with blocks := (S.node k).blocks ++ [(hash, block)] }
      have ht : Tree S.headerRoot c := hI.tree.of_headers rfl
      have ⟨htip, A, path, s, hl, hacc⟩ := hI.validated
      have hvc : Validated c S.accept := by
        refine ⟨htip, A, path, s, by rw [lineage_headers (n := S.node k) (n' := c) rfl]; exact hl, ?_⟩
        refine Accepts.mono (n := S.node k) (fun y b hb => ?_) hacc
        unfold findBlock at hb ⊢
        show (((S.node k).blocks ++ [(hash, block)]).find? fun (entry : ByteArray × β) => bytesEqual entry.1 y.hash).map
          Prod.snd = some b
        rw [List.find?_append]
        cases hf' : (S.node k).blocks.find? (fun (entry : ByteArray × β) => bytesEqual entry.1 y.hash) with
        | none => rw [hf'] at hb; cases hb
        | some e => rw [hf'] at hb; simpa using hb
      refine updateTip_keeps ht hRootHeight hvc hAccept (x := x) hx ?_ hDeep
      unfold IsHonest at hh ⊢
      rw [lineage_headers (n := S.node k) (n' := c) rfl]
      exact hh
  | blockBTokenRejected hash =>
    have hnode : S.node (k + 1) = ((S.node k).backOffRejected S.installAt hash).updateTip S.accept S.installAt := by
      rw [S.node_succ he]
      rfl
    have ⟨t, _, v, _, _, hsub, hkeep⟩ := backOff_spec hRoot hI hash
    have hmem : EventForkChoice.blockBTokenRejected hash ∈ S.eventsBefore ++ S.eventsRace :=
      List.mem_append_right _ (List.mem_of_getElem? he)
    have hxr := hkeep x hx fun a ha hah => hRejected hash hmem (hah ▸ honest_hash_mem hh ha)
    rw [hnode] at hDeep ⊢
    refine updateTip_keeps t hRootHeight v hAccept hxr ?_ hDeep
    unfold IsHonest at hh ⊢
    rw [lineage_step_eq hI.tree t (fun y hy => Or.inl (hsub hy)) x hx hxr]
    exact hh

end RaceSetting


theorem reinstall_exists {r : HeaderAnchored} {c : NodeForkChoice β σ} (installAt : HeaderAnchored → σ) (ht : Tree r c)
    (hRootHeight : r.height = 0) {x : HeaderAnchored} (hx : x ∈ c.headers) (hn : c.getPathFromBase x = none) :
    ∃ B, B ∈ c.lineage x ∧
      c.reinstallWhenForkBelowBase installAt x = { c with base := B, stateBase := installAt B, tip := B } := by
  have heq : c.reinstallWhenForkBelowBase installAt x =
      match c.getPathFromBase x with
      | some _ => c
      | none =>
        match (c.getAncestors x).find? fun (ancestor : HeaderAnchored) => ancestor.height == x.height - BITCOIN_REORG_MARGIN with
        | some baseNew => { c with base := baseNew, stateBase := installAt baseNew, tip := baseNew }
        | none => c := rfl
  rw [heq, hn]
  cases hf : (c.getAncestors x).find? fun (ancestor : HeaderAnchored) => ancestor.height == x.height - BITCOIN_REORG_MARGIN with
  | none =>
    exfalso
    rw [List.find?_eq_none, getAncestors_eq ht hx] at hf
    have ⟨y, hy, hyh⟩ := lineage_heights ht x hx (x.height - BITCOIN_REORG_MARGIN) (by omega) (by omega)
    exact hf y hy (by simp [hyh])
  | some B =>
    have hmem := List.mem_of_find?_eq_some hf
    rw [getAncestors_eq ht hx] at hmem
    exact ⟨B, hmem, rfl⟩

theorem not_root_of_after {r : HeaderAnchored} {n : NodeForkChoice β σ} (ht : Tree r n) (hRootHeight : r.height = 0)
    {x y : HeaderAnchored} (hx : x ∈ n.headers) {A path : List HeaderAnchored} (hl : n.lineage x = A ++ y :: path)
    {s : HeaderAnchored} (hs : s ∈ path) : s ≠ r := by
  intro hsr
  subst hsr
  have hhead := lineage_head ht hRootHeight hx
  have hnd := lineage_nodup n x
  rw [hl] at hhead hnd
  cases A with
  | nil =>
    simp at hhead
    subst hhead
    simp only [List.nil_append, List.nodup_cons] at hnd
    exact hnd.1 hs
  | cons a A =>
    simp at hhead
    subst hhead
    simp only [List.cons_append, List.nodup_cons] at hnd
    exact hnd.1 (by simp [hs])

namespace RaceSetting

variable (S : RaceSetting β σ)

structure Hyp : Prop where
  rootPrevious : S.headerRoot.hashPrevious = none
  rootHeight : S.headerRoot.height = 0
  events : IsBitcoinStack S.headerRoot.hashBlockBitcoin (S.eventsBefore ++ S.eventsRace)
  accept : ∀ (state : σ) (header : HeaderAnchored) (block : β), header.hash ∈ S.hashesHonest →
    ∃ stateNext, S.accept state header block = .ok stateNext
  rejected : ∀ hash, EventForkChoice.blockBTokenRejected hash ∈ S.eventsBefore ++ S.eventsRace → hash ∉ S.hashesHonest
  deep : ∀ k ≤ S.eventsRace.length, ∃ G ∈ (S.node k).lineage (S.node k).tip,
    IsHonest S.hashesHonest (S.node k) G ∧ (S.node k).tip.height ≤ G.height + 2048

theorem origin_entry {k i : Nat} {h : ByteArray} (hi : IndexOf (S.history k).1 h i) :
    ∃ o, (S.origins k)[i]? = some (h, o) := by
  have h1 : ((S.origins k).map Prod.fst)[i]? = some h := by rw [S.origins_fst k]; exact hi
  rw [List.getElem?_map] at h1
  cases h2 : (S.origins k)[i]? with
  | none => rw [h2] at h1; cases h1
  | some entry =>
    rw [h2] at h1
    simp at h1
    exact ⟨entry.2, by rw [← h1]⟩

theorem event_some {k : Nat} (hk : k < S.eventsRace.length) : ∃ e, S.eventsRace[k]? = some e :=
  ⟨S.eventsRace[k], List.getElem?_eq_getElem hk⟩

theorem indexOf_succ {k : Nat} {e : EventForkChoice β} (he : S.eventsRace[k]? = some e) {h : ByteArray} {i : Nat}
    (hi : IndexOf (S.history k).1 h i) (hil : i < (S.history (k + 1)).1.length) :
    IndexOf (S.history (k + 1)).1 h i ∧ (S.origins (k + 1))[i]? = (S.origins k)[i]? := by
  have hlen := S.origins_length k
  have hil' := hi.lt
  rw [S.history_succ he] at hil ⊢
  rw [S.origins_succ he]
  cases e with
  | blockBitcoin hash anchors =>
    simp only [stackNext, stackOriginNext]
    exact ⟨hi.append, List.getElem?_append_left (by omega)⟩
  | rollBackBlockBitcoin hash =>
    simp only [stackNext, stackOriginNext] at hil ⊢
    simp only [List.length_dropLast] at hil
    refine ⟨?_, by rw [List.getElem?_dropLast, ite_eq_left_of_eq_true _ _ (eq_true (by omega))]⟩
    unfold IndexOf at hi ⊢
    rw [List.map_dropLast, List.getElem?_dropLast, ite_eq_left_of_eq_true _ _ (eq_true (by simp; omega))]
    exact hi
  | blockBToken hash block =>
    exact ⟨hi, rfl⟩
  | blockBTokenRejected hash =>
    exact ⟨hi, rfl⟩

theorem history_max_mono : ∀ (d k : Nat), (S.history k).2 ≤ (S.history (k + d)).2
  | 0, _ => Nat.le_refl _
  | d + 1, k => by
    have ih := history_max_mono d k
    rw [show k + (d + 1) = (k + d) + 1 by omega]
    cases he : S.eventsRace[k + d]? with
    | none => rw [S.history_none he]; exact ih
    | some e => rw [S.history_succ he]; exact Nat.le_trans ih (Nat.le_max_left _ _)

theorem final_survives (H : S.Hyp) {i k1 : Nat} (hm : i + 7 ≤ (S.history k1).2) (hil : i < (S.history k1).1.length) :
    ∀ d, k1 + d ≤ S.eventsRace.length → i < (S.history (k1 + d)).1.length
  | 0, _ => hil
  | d + 1, hd => by
    have ih := final_survives H hm hil d (by omega)
    obtain ⟨e, he⟩ := S.event_some (k := k1 + d) (by omega)
    rw [show k1 + (d + 1) = (k1 + d) + 1 by omega, S.history_succ he]
    have hmono := S.history_max_mono d k1
    cases e with
    | blockBitcoin hash anchors => simp [stackNext]; omega
    | rollBackBlockBitcoin hash =>
      have ⟨anchors, _, hv⟩ := S.valid_at H.events he
      simp only [stackNext, List.length_dropLast]
      omega
    | blockBToken hash block => exact ih
    | blockBTokenRejected hash => exact ih

theorem persist (H : S.Hyp) {x : HeaderAnchored} {i : Nat} :
    ∀ (d k1 : Nat), k1 + d ≤ S.eventsRace.length → x ∈ (S.node k1).headers →
      IsHonest S.hashesHonest (S.node k1) x → IndexOf (S.history k1).1 x.hashBlockBitcoin i →
      (∀ k', k1 ≤ k' → k' ≤ k1 + d → i < (S.history k').1.length) →
      x ∈ (S.node (k1 + d)).headers ∧ (S.node (k1 + d)).lineage x = (S.node k1).lineage x ∧
        IndexOf (S.history (k1 + d)).1 x.hashBlockBitcoin i
  | 0, _, _, hx, _, hi, _ => ⟨hx, rfl, hi⟩
  | d + 1, k1, hd, hx, hh, hi, hsurv => by
    have ⟨hx', hl, hi'⟩ := persist H d k1 (by omega) hx hh hi (fun k' h1 h2 => hsurv k' h1 (by omega))
    obtain ⟨e, he⟩ := S.event_some (k := k1 + d) (by omega)
    have hh' : IsHonest S.hashesHonest (S.node (k1 + d)) x := by unfold IsHonest at hh ⊢; rw [hl]; exact hh
    have hil : i < (S.history (k1 + d + 1)).1.length := hsurv _ (by omega) (by omega)
    have hx2 := S.keep_old H.rootPrevious H.rootHeight H.events H.accept H.rejected he (H.deep _ (by omega)) hx' hh' hi' hil
    have hl2 := S.lineage_succ H.rootPrevious H.events he hx' hx2
    rw [show k1 + (d + 1) = k1 + d + 1 by omega]
    exact ⟨hx2, hl2.trans hl, (S.indexOf_succ he hi' hil).1⟩

theorem origins_inv (H : S.Hyp) : ∀ k, k ≤ S.eventsRace.length → ∀ x ∈ (S.node k).headers, x ≠ S.headerRoot →
    ∃ i, IndexOf (S.history k).1 x.hashBlockBitcoin i ∧
      (((S.origins k)[i]? = some (x.hashBlockBitcoin, none) ∧ x ∈ (S.node 0).headers ∧
          (S.node k).lineage x = (S.node 0).lineage x) ∨
        ∃ j, j < k ∧ (S.origins k)[i]? = some (x.hashBlockBitcoin, some j) ∧ ∃ anchors,
          S.eventsRace[j]? = some (.blockBitcoin x.hashBlockBitcoin anchors) ∧ x ∈ S.headersNew j x.hashBlockBitcoin anchors ∧
          (S.node k).lineage x = (S.inserted j x.hashBlockBitcoin anchors).lineage x)
  | 0, _, x, hx, hr => by
    have hI := S.inv_at H.rootPrevious H.events 0
    have ⟨i, hi⟩ := hI.anchoring.index hx hr
    have ⟨o, ho⟩ := S.origin_entry hi
    have hon : o = none := foldl_origins_none S.eventsBefore [] (by simp) _ (List.mem_of_getElem? ho)
    subst hon
    exact ⟨i, hi, Or.inl ⟨ho, hx, rfl⟩⟩
  | k + 1, hk, x, hx, hr => by
    obtain ⟨e, he⟩ := S.event_some (k := k) (by omega)
    have hI1 := S.inv_at H.rootPrevious H.events (k + 1)
    have ⟨i', hi'⟩ := hI1.anchoring.index hx hr
    rcases S.step_sub he x hx with hxk | ⟨hash, anchors, rfl, hxn⟩
    · have ⟨i, hi, hcase⟩ := origins_inv H k (by omega) x hxk hr
      have hil : i < (S.history (k + 1)).1.length := by
        have hI := S.inv_at H.rootPrevious H.events k
        rw [S.history_succ he] at hi' ⊢
        cases e with
        | blockBitcoin hash anchors => simp only [stackNext, List.length_append]; have := hi.lt; omega
        | rollBackBlockBitcoin hash =>
          simp only [stackNext] at hi' ⊢
          unfold IndexOf at hi'
          rw [List.map_dropLast, List.getElem?_dropLast] at hi'
          split at hi'
          · rename_i hlt
            have := IndexOf.unique hI.anchoring.distinct hi hi'
            simp at hlt
            simp only [List.length_dropLast]
            omega
          · cases hi'
        | blockBToken hash block => exact hi.lt
        | blockBTokenRejected hash => exact hi.lt
      have ⟨hidx, horig⟩ := S.indexOf_succ he hi hil
      have hlin := S.lineage_succ H.rootPrevious H.events he hxk hx
      refine ⟨i, hidx, ?_⟩
      rw [horig, hlin]
      rcases hcase with ⟨h1, h2, h3⟩ | ⟨j, hj, h1, anchors, h2, h3, h4⟩
      · exact Or.inl ⟨h1, h2, h3⟩
      · exact Or.inr ⟨j, by omega, h1, anchors, h2, h3, h4⟩
    · have hgood := S.inserted_good H.rootPrevious H.events he
      have ⟨hhbb, _, _⟩ := hgood.2.2.2.2.2.2 x hxn
      subst hhbb
      have hxi : x ∈ (S.inserted k x.hashBlockBitcoin anchors).headers := by
        rw [hgood.2.2.2.2.1]
        exact List.mem_append_right _ hxn
      have hlen := S.origins_length k
      refine ⟨(S.history k).1.length, ?_, Or.inr ⟨k, by omega, ?_, anchors, he, hxn,
        S.lineage_succ_inserted H.rootPrevious H.events he hxi hx⟩⟩
      · rw [S.history_succ he]
        exact indexOf_top _ _
      · rw [S.origins_succ he]
        simp only [stackOriginNext]
        rw [List.getElem?_append_right (by omega), show (S.history k).1.length - (S.origins k).length = 0 by omega]
        rfl

theorem tip_ge_final (H : S.Hyp)
    (hBlocks : ∀ k ≤ S.eventsRace.length, ∀ header ∈ (S.node k).headers, IsHonest S.hashesHonest (S.node k) header →
      S.FinalHeader k header → ((S.node k).findBlock header).isSome)
    {k : Nat} (hk : k ≤ S.eventsRace.length) {x : HeaderAnchored} (hx : x ∈ (S.node k).headers)
    (hh : IsHonest S.hashesHonest (S.node k) x) (hf : S.FinalHeader k x) : x.height ≤ (S.node k).tip.height := by
  have hI := S.inv_at H.rootPrevious H.events k
  have ht := hI.tree
  refine Classical.byContradiction fun hgt => ?_
  have hgt' : x.height > (S.node k).tip.height := by omega
  have hxr : x ≠ S.headerRoot := fun he => by rw [he, H.rootHeight] at hgt'; omega
  have hfinal : ∀ s ∈ (S.node k).lineage x, s ≠ S.headerRoot → ((S.node k).findBlock s).isSome := by
    intro s hs hsr
    refine hBlocks k hk s (lineage_sub _ x hx s hs) (honest_of_mem_lineage hh hs) ?_
    obtain ⟨i, hi, him⟩ := hf
    have ⟨i1, j1, hi1, hj1, hle⟩ := lineage_index H.rootPrevious ht hI.anchoring x hx s hs hsr
    have := hi1.unique hI.anchoring.distinct hi
    exact ⟨j1, hj1, by omega⟩
  have hfork : (((S.node k).getPathFromFork x).all fun (step : HeaderAnchored) => ((S.node k).findBlock step).isSome) = true := by
    refine List.all_eq_true.mpr fun s hs => ?_
    have hsl := getPathFromFork_sub ht hx s hs
    refine hfinal s hsl fun hsr => ?_
    subst hsr
    unfold getPathFromFork at hs
    rw [getAncestors_eq ht hx] at hs
    have hhead := lineage_head ht H.rootHeight hx
    have hnd := lineage_nodup (S.node k) x
    obtain ⟨rest, hrest⟩ : ∃ rest, (S.node k).lineage x = S.headerRoot :: rest := by
      cases hl : (S.node k).lineage x with
      | nil => rw [hl] at hhead; cases hhead
      | cons a rest => rw [hl] at hhead; simp at hhead; exact ⟨rest, by rw [hhead]⟩
    rw [hrest] at hs hnd
    have hanc : (S.node k).isAncestorOfTip S.headerRoot = true :=
      (isAncestorOfTip_iff ht hI.validated.1 S.headerRoot).mpr ⟨S.headerRoot, root_mem_lineage ht H.rootHeight hI.validated.1, rfl⟩
    rw [List.dropWhile_cons_of_pos hanc] at hs
    exact (List.nodup_cons.mp hnd).1 ((List.dropWhile_sublist _).subset hs)
  have hcontra : ∀ (R : NodeForkChoice β σ) (A path : List HeaderAnchored), R.headers = (S.node k).headers →
      (S.node k).reinstallWhenForkBelowBase S.installAt x = R → R.lineage x = A ++ R.base :: path →
      R.getPathFromBase x = some path → False := by
    intro R A path hRh hR hl hp
    have ⟨step, hstep, hnone⟩ := hI.longest x hx hgt' hfork path (by rw [hR]; exact hp)
    have hRt : Tree S.headerRoot R := ht.of_headers hRh
    have hxR : x ∈ R.headers := by rw [hRh]; exact hx
    have hsl : step ∈ (S.node k).lineage x := by
      rw [← lineage_headers hRh x, hl]
      simp [hstep]
    have := hfinal step hsl (not_root_of_after hRt H.rootHeight hxR hl hstep)
    rw [hnone] at this
    cases this
  cases hp : (S.node k).getPathFromBase x with
  | some path =>
    have ⟨A, hA⟩ := lineage_of_getPathFromBase ht hx hI.validated.base_mem hp
    rcases reinstall_cases S.installAt ht hx with ⟨_, he⟩ | ⟨hn, _⟩ | ⟨hn, _⟩
    · exact hcontra (S.node k) A path rfl he hA hp
    · rw [hp] at hn; cases hn
    · rw [hp] at hn; cases hn
  | none =>
    have ⟨B, hB, he⟩ := reinstall_exists S.installAt ht H.rootHeight hx hp
    let R : NodeForkChoice β σ := { S.node k with base := B, stateBase := S.installAt B, tip := B }
    have hRt : Tree S.headerRoot R := ht.of_headers rfl
    obtain ⟨A, path, hAB⟩ := List.append_of_mem hB
    have hlR : R.lineage x = A ++ R.base :: path := by rw [lineage_headers (n := S.node k) (n' := R) rfl]; exact hAB
    exact hcontra R A path rfl he hlR (getPathFromBase_of_lineage hRt (by show x ∈ (S.node k).headers; exact hx) hlR)

end RaceSetting


namespace RaceSetting

variable (S : RaceSetting β σ)

theorem indexOf_of_origin {k i : Nat} {h : ByteArray} {o : Option Nat} (hi : (S.origins k)[i]? = some (h, o)) :
    IndexOf (S.history k).1 h i := by
  unfold IndexOf
  rw [← S.origins_fst k, List.getElem?_map, hi]
  rfl

theorem origin_some (H : S.Hyp) {k : Nat} (hk : k ≤ S.eventsRace.length) {x : HeaderAnchored}
    (hx : x ∈ (S.node k).headers) (hxr : x ≠ S.headerRoot) {i j : Nat}
    (hi : (S.origins k)[i]? = some (x.hashBlockBitcoin, some j)) :
    j < k ∧ ∃ anchors, S.eventsRace[j]? = some (.blockBitcoin x.hashBlockBitcoin anchors) ∧
      x ∈ S.headersNew j x.hashBlockBitcoin anchors ∧
      (S.node k).lineage x = (S.inserted j x.hashBlockBitcoin anchors).lineage x := by
  have hI := S.inv_at H.rootPrevious H.events k
  have ⟨i', hi', hcase⟩ := S.origins_inv H k hk x hx hxr
  have hii := hi'.unique hI.anchoring.distinct (S.indexOf_of_origin hi)
  subst hii
  rcases hcase with ⟨h1, _, _⟩ | ⟨j', hj', h1, anchors, h2, h3, h4⟩
  · rw [hi] at h1; cases h1
  · rw [hi] at h1
    simp only [Option.some.injEq, Prod.mk.injEq, true_and] at h1
    subst h1
    exact ⟨hj', anchors, h2, h3, h4⟩

theorem origin_none (H : S.Hyp) {k : Nat} (hk : k ≤ S.eventsRace.length) {x : HeaderAnchored}
    (hx : x ∈ (S.node k).headers) (hxr : x ≠ S.headerRoot) {i : Nat}
    (hi : (S.origins k)[i]? = some (x.hashBlockBitcoin, none)) :
    x ∈ (S.node 0).headers ∧ (S.node k).lineage x = (S.node 0).lineage x := by
  have hI := S.inv_at H.rootPrevious H.events k
  have ⟨i', hi', hcase⟩ := S.origins_inv H k hk x hx hxr
  have hii := hi'.unique hI.anchoring.distinct (S.indexOf_of_origin hi)
  subst hii
  rcases hcase with ⟨_, h2, h3⟩ | ⟨j', _, h1, _⟩
  · exact ⟨h2, h3⟩
  · rw [hi] at h1; cases h1

theorem headersNew_single (H : S.Hyp) {j : Nat} {hash : ByteArray} {anchors : List TXOutputTokenAnchor}
    (he : S.eventsRace[j]? = some (.blockBitcoin hash anchors)) {x : HeaderAnchored}
    (hx : x ∈ S.headersNew j hash anchors) : S.headersNew j hash anchors = [x] := by
  have hlen := (S.inserted_good H.rootPrevious H.events he).2.2.2.2.2.1
  generalize S.headersNew j hash anchors = l at hlen hx ⊢
  match l, hlen, hx with
  | [a], _, hx => simp at hx; rw [hx]
  | _ :: _ :: _, h, _ => simp at h

theorem origin_unique (H : S.Hyp) {k : Nat} (hk : k ≤ S.eventsRace.length) {x y : HeaderAnchored}
    (hx : x ∈ (S.node k).headers) (hxr : x ≠ S.headerRoot) (hy : y ∈ (S.node k).headers) (hyr : y ≠ S.headerRoot)
    {ix iy j : Nat} (hix : (S.origins k)[ix]? = some (x.hashBlockBitcoin, some j))
    (hiy : (S.origins k)[iy]? = some (y.hashBlockBitcoin, some j)) : x = y := by
  have ⟨_, ax, hex, hxn, _⟩ := S.origin_some H hk hx hxr hix
  have ⟨_, ay, hey, hyn, _⟩ := S.origin_some H hk hy hyr hiy
  rw [hex] at hey
  simp only [Option.some.injEq, EventForkChoice.blockBitcoin.injEq] at hey
  obtain ⟨h1, h2⟩ := hey
  rw [← h1, ← h2] at hyn
  have := S.headersNew_single H hex hxn
  rw [this] at hyn
  simp at hyn
  exact hyn.symm

theorem slot_of_header (H : S.Hyp) {k : Nat} (hk : k ≤ S.eventsRace.length) {x : HeaderAnchored}
    (hx : x ∈ (S.node k).headers) (hxr : x ≠ S.headerRoot) {i j : Nat}
    (hi : (S.origins k)[i]? = some (x.hashBlockBitcoin, some j)) (hm : i + 7 ≤ (S.history k).2) :
    j < k ∧ (IsHonest S.hashesHonest (S.node k) x → S.slot k j = some .honest) ∧
      (¬IsHonest S.hashesHonest (S.node k) x → S.slot k j = some .attacker) := by
  have ⟨hj, anchors, he, hxn, hl⟩ := S.origin_some H hk hx hxr hi
  have hnew := S.headersNew_single H he hxn
  have hfin : S.FinalEvent k j := ⟨i, x.hashBlockBitcoin, hi, hm⟩
  have hiff : IsHonest S.hashesHonest (S.inserted j x.hashBlockBitcoin anchors) x ↔ IsHonest S.hashesHonest (S.node k) x := by
    unfold IsHonest
    rw [hl]
  refine ⟨hj, fun hh => ?_, fun hh => ?_⟩
  · unfold slot classify
    simp only [he, hfin, ↓reduceIte, hnew, hiff.mpr hh]
  · have hh' : ¬IsHonest S.hashesHonest (S.inserted j x.hashBlockBitcoin anchors) x := fun h => hh (hiff.mp h)
    unfold slot classify
    simp only [he, hfin, ↓reduceIte, hnew, hh']

theorem honest_slot_header (H : S.Hyp) {k j : Nat} (hk : k ≤ S.eventsRace.length) (hs : S.slot k j = some .honest) :
    ∃ x, x ∈ (S.node k).headers ∧ IsHonest S.hashesHonest (S.node k) x ∧ x ≠ S.headerRoot ∧ x ∉ (S.node j).headers ∧
      j < k ∧ ∃ i, (S.origins k)[i]? = some (x.hashBlockBitcoin, some j) ∧ i + 7 ≤ (S.history k).2 := by
  unfold slot at hs
  split at hs
  · rename_i hash anchors he
    split at hs
    · rename_i hfin
      simp only [Option.some.injEq] at hs
      obtain ⟨i, h, hi, hm⟩ := hfin
      have hjk : j < k := S.origins_lt k _ (List.mem_of_getElem? hi) j rfl
      have hij1 := S.origins_stable (k' := j + 1) (by omega) k (by omega) hi
      have ⟨anchors', he', hil⟩ := S.origins_pushed hij1
      rw [he] at he'
      simp only [Option.some.injEq, EventForkChoice.blockBitcoin.injEq] at he'
      obtain ⟨hh, ha⟩ := he'
      subst hh
      subst ha
      unfold classify at hs
      split at hs
      · cases hs
      · rename_i x rest hnew
        split at hs
        · rename_i hhon
          have hgood := S.inserted_good H.rootPrevious H.events he
          have hxn : x ∈ S.headersNew j hash anchors := by rw [hnew]; simp
          have ⟨hhbb, hxnj, _⟩ := hgood.2.2.2.2.2.2 x hxn
          have hxi : x ∈ (S.inserted j hash anchors).headers := by
            rw [hgood.2.2.2.2.1]; exact List.mem_append_right _ hxn
          have hx1 := S.keep_inserted H.rootPrevious H.rootHeight H.events H.accept he (H.deep _ (by omega)) hxi hhon
          have hl1 := S.lineage_succ_inserted H.rootPrevious H.events he hxi hx1
          have hh1 : IsHonest S.hashesHonest (S.node (j + 1)) x := by unfold IsHonest at hhon ⊢; rw [hl1]; exact hhon
          have hlen := S.origins_length j
          have hidx : IndexOf (S.history (j + 1)).1 x.hashBlockBitcoin i := by
            rw [S.history_succ he, hhbb, hil, hlen]
            exact indexOf_top _ _
          have ⟨hxk, hlk, _⟩ := S.persist H (k - (j + 1)) (j + 1) (by omega) hx1 hh1 hidx (fun k' h1 h2 => by
            have := S.origins_stable (k' := k') (by omega) k (by omega) hi
            rw [← S.origins_length k']
            exact (List.getElem?_eq_some_iff.mp this).1)
          rw [show j + 1 + (k - (j + 1)) = k by omega] at hxk hlk
          have hxr : x ≠ S.headerRoot := by
            intro he2
            have hI := S.inv_at H.rootPrevious H.events (j + 1)
            rw [he2] at hidx
            have ⟨hlt, hget⟩ := List.getElem?_eq_some_iff.mp hidx
            have hmem : (S.headerRoot.hashBlockBitcoin) ∈ (S.history (j + 1)).1.map Prod.fst := by
              rw [← hget]; exact List.getElem_mem hlt
            obtain ⟨entry, hentry, hentry1⟩ := List.mem_map.mp hmem
            exact hI.anchoring.rootOff entry hentry hentry1
          refine ⟨x, hxk, by unfold IsHonest; rw [hlk]; exact hh1, hxr, hxnj, hjk, i, by rw [hhbb]; exact hi, hm⟩
        · cases hs
    · cases hs
  · cases hs

end RaceSetting


theorem split_last {α : Type} (Q : α → Prop) : ∀ (L : List α), (∃ x ∈ L, Q x) →
    ∃ A z B, L = A ++ z :: B ∧ Q z ∧ ∀ b ∈ B, ¬Q b
  | [], ⟨_, hx, _⟩ => by simp at hx
  | a :: L, ⟨x, hx, hq⟩ => by
    by_cases h : ∃ y ∈ L, Q y
    · have ⟨A, z, B, hL, hz, hB⟩ := split_last Q L h
      exact ⟨a :: A, z, B, by rw [hL]; rfl, hz, hB⟩
    · have ha : Q a := by
        rcases List.mem_cons.mp hx with rfl | hx
        · exact hq
        · exact absurd ⟨x, hx, hq⟩ h
      exact ⟨[], a, L, rfl, ha, fun b hb hqb => h ⟨b, hb, hqb⟩⟩

theorem length_filter_split {α : Type} (p : α → Bool) : ∀ (l : List α),
    l.length = (l.filter p).length + (l.filter fun (a : α) => !p a).length
  | [] => rfl
  | a :: l => by
    have := length_filter_split p l
    by_cases h : p a <;> simp [h] <;> omega

namespace RaceSetting

variable (S : RaceSetting β σ)

theorem not_root_of_index (H : S.Hyp) {k i : Nat} {x : HeaderAnchored}
    (hi : IndexOf (S.history k).1 x.hashBlockBitcoin i) : x ≠ S.headerRoot := by
  intro he
  have hI := S.inv_at H.rootPrevious H.events k
  rw [he] at hi
  have ⟨hlt, hget⟩ := List.getElem?_eq_some_iff.mp hi
  have hmem : S.headerRoot.hashBlockBitcoin ∈ (S.history k).1.map Prod.fst := by
    rw [← hget]; exact List.getElem_mem hlt
  obtain ⟨entry, hentry, hentry1⟩ := List.mem_map.mp hmem
  exact hI.anchoring.rootOff entry hentry hentry1

theorem persist_final (H : S.Hyp) {x : HeaderAnchored} (hx : x ∈ (S.node 0).headers)
    (hh : IsHonest S.hashesHonest (S.node 0) x) (hf : S.FinalHeader 0 x) {k : Nat} (hk : k ≤ S.eventsRace.length) :
    x ∈ (S.node k).headers ∧ (S.node k).lineage x = (S.node 0).lineage x ∧ S.FinalHeader k x := by
  obtain ⟨i, hi, hm⟩ := hf
  have hsurv := S.final_survives H hm hi.lt
  have ⟨h1, h2, h3⟩ := S.persist H k 0 (by omega) hx hh hi (fun k' _ h2 => by
    have := hsurv k' (by omega)
    simpa using this)
  simp only [Nat.zero_add] at h1 h2 h3
  have hmono := S.history_max_mono k 0
  simp only [Nat.zero_add] at hmono
  exact ⟨h1, h2, i, h3, by omega⟩

theorem honest_count_le (H : S.Hyp)
    (hBlocks : ∀ k ≤ S.eventsRace.length, ∀ header ∈ (S.node k).headers, IsHonest S.hashesHonest (S.node k) header →
      S.FinalHeader k header → ((S.node k).findBlock header).isSome)
    {k : Nat} (hk : k ≤ S.eventsRace.length) :
    ((List.range k).filter fun (j : Nat) => decide (S.slot k j = some .honest)).length + S.heightHonestStart ≤
      (S.node k).tip.height := by
  have hI := S.inv_at H.rootPrevious H.events k
  have ht := hI.tree
  have hbase : S.heightHonestStart ≤ (S.node k).tip.height ∧ ∀ j, S.slot k j = some .honest →
      ∀ x, x ∈ (S.node k).headers → IsHonest S.hashesHonest (S.node k) x → x ∉ (S.node j).headers →
        x ≠ S.headerRoot → j < k → S.heightHonestStart < x.height := by
    rcases heightTallest_spec (S.node 0).headers
      (fun (x : HeaderAnchored) => IsHonest S.hashesHonest (S.node 0) x ∧ S.FinalHeader 0 x) with h0 | ⟨Y, hY, ⟨hYh, hYf⟩, hYe⟩
    · have h0' : S.heightHonestStart = 0 := h0
      refine ⟨by omega, fun j _ x hx _ _ hxr _ => ?_⟩
      rw [h0']
      refine Nat.pos_of_ne_zero fun hz => hxr ?_
      exact eq_root_of_height ht hx (by omega)
    · have hYe' : Y.height = S.heightHonestStart := hYe
      have ⟨hYk, hYlk, hYfk⟩ := S.persist_final H hY hYh hYf hk
      have hYhk : IsHonest S.hashesHonest (S.node k) Y := by unfold IsHonest at hYh ⊢; rw [hYlk]; exact hYh
      refine ⟨by rw [← hYe']; exact S.tip_ge_final H hBlocks hk hYk hYhk hYfk, fun j _ x hx hxh hxj _ hjk => ?_⟩
      refine Classical.byContradiction fun hle => ?_
      have ⟨hYj, hYlj, _⟩ := S.persist_final H hY hYh hYf (k := j) (by omega)
      have ⟨hlY, hpY⟩ := lineage_positions ht H.rootHeight Y hYk
      have hpos := hpY x.height (by omega)
      cases hy : ((S.node k).lineage Y)[x.height]? with
      | none => rw [hy] at hpos; cases hpos
      | some y =>
        rw [hy] at hpos
        simp only [Option.map_some, Option.some.injEq] at hpos
        have hyl : y ∈ (S.node k).lineage Y := List.mem_of_getElem? hy
        have hym : y ∈ (S.node k).headers := lineage_sub _ Y hYk y hyl
        have hyh : IsHonest S.hashesHonest (S.node k) y := honest_of_mem_lineage hYhk hyl
        have hxy := honest_height_eq ht H.rootHeight hx hym hxh hyh hpos.symm
        subst hxy
        rw [hYlk, ← hYlj] at hyl
        exact hxj (lineage_sub _ Y hYj _ hyl)
  have ⟨hH0, hgt⟩ := hbase
  have hle := length_le_of_rel ((List.range k).filter fun (j : Nat) => decide (S.slot k j = some .honest))
    (List.range' (S.heightHonestStart + 1) ((S.node k).tip.height - S.heightHonestStart))
    (fun (j h : Nat) => ∃ (x : HeaderAnchored) (i : Nat), x ∈ (S.node k).headers ∧ IsHonest S.hashesHonest (S.node k) x ∧
      (S.origins k)[i]? = some (x.hashBlockBitcoin, some j) ∧ x.height = h)
    ((List.nodup_range).filter _)
    (fun j hj => by
      have hs : S.slot k j = some .honest := by simpa using (List.mem_filter.mp hj).2
      have ⟨x, hx, hxh, hxr, hxj, hjk, i, hi, hm⟩ := S.honest_slot_header H hk hs
      refine ⟨x.height, ?_, x, i, hx, hxh, hi, rfl⟩
      have h1 := hgt j hs x hx hxh hxj hxr hjk
      have h2 := S.tip_ge_final H hBlocks hk hx hxh ⟨i, S.indexOf_of_origin hi, hm⟩
      simp only [List.mem_range'_1]
      omega)
    (fun j1 _ j2 _ h hR1 hR2 => by
      obtain ⟨x1, i1, hx1, hh1, hi1, he1⟩ := hR1
      obtain ⟨x2, i2, hx2, hh2, hi2, he2⟩ := hR2
      have := honest_height_eq ht H.rootHeight hx1 hx2 hh1 hh2 (he1.trans he2.symm)
      subst this
      have h12 := (S.indexOf_of_origin hi1).unique hI.anchoring.distinct (S.indexOf_of_origin hi2)
      subst h12
      rw [hi1] at hi2
      simp at hi2
      exact hi2)
  simp only [List.length_range'] at hle
  omega

open Classical in
theorem tip_bound (H : S.Hyp) {k : Nat} (hk : k ≤ S.eventsRace.length) (M : Nat)
    (hM : ∀ z ∈ (S.node k).lineage (S.node k).tip, (z = S.headerRoot ∨ IsHonest S.hashesHonest (S.node k) z ∨
      ∃ i : Nat, (S.origins k)[i]? = some (z.hashBlockBitcoin, none)) → z.height ≤ M) :
    (S.node k).tip.height ≤ M + ((List.range k).filter fun (j : Nat) => decide (S.slot k j = some .attacker)).length + 6 := by
  have hI := S.inv_at H.rootPrevious H.events k
  have ht := hI.tree
  have htip := hI.validated.1
  let Q := fun (z : HeaderAnchored) => z = S.headerRoot ∨ IsHonest S.hashesHonest (S.node k) z ∨
      ∃ i : Nat, (S.origins k)[i]? = some (z.hashBlockBitcoin, none)
  have ⟨A, z, B, hL, hz, hB⟩ := split_last Q ((S.node k).lineage (S.node k).tip)
    ⟨S.headerRoot, root_mem_lineage ht H.rootHeight htip, Or.inl rfl⟩
  have hzM := hM z (by rw [hL]; simp) hz
  have ⟨hlen, hpos⟩ := lineage_positions ht H.rootHeight _ htip
  have hzh : z.height = A.length := by
    have := hpos A.length (by rw [hL]; simp)
    rw [hL, List.getElem?_append_right (Nat.le_refl _), Nat.sub_self] at this
    simpa using this
  rw [hL] at hlen
  simp only [List.length_append, List.length_cons] at hlen
  have hBsub : ∀ b ∈ B, b ∈ (S.node k).lineage (S.node k).tip := fun b hb => by rw [hL]; simp [hb]
  have hBnd : B.Nodup := by
    have := lineage_nodup (S.node k) (S.node k).tip
    rw [hL, List.nodup_append] at this
    exact (List.nodup_cons.mp this.2.1).2
  have hBfacts : ∀ b ∈ B, b ∈ (S.node k).headers ∧ b ≠ S.headerRoot ∧ ¬IsHonest S.hashesHonest (S.node k) b ∧
      ∃ i j, IndexOf (S.history k).1 b.hashBlockBitcoin i ∧ (S.origins k)[i]? = some (b.hashBlockBitcoin, some j) := by
    intro b hb
    have hbm := lineage_sub _ _ htip b (hBsub b hb)
    have hq := hB b hb
    have hbr : b ≠ S.headerRoot := fun h => hq (Or.inl h)
    have hbh : ¬IsHonest S.hashesHonest (S.node k) b := fun h => hq (Or.inr (Or.inl h))
    have ⟨i, hi⟩ := hI.anchoring.index hbm hbr
    have ⟨o, ho⟩ := S.origin_entry hi
    cases o with
    | none => exact absurd (Or.inr (Or.inr ⟨i, ho⟩)) hq
    | some j => exact ⟨hbm, hbr, hbh, i, j, hi, ho⟩
  have hsplit := length_filter_split (fun (b : HeaderAnchored) => decide (S.FinalHeader k b)) B
  have hf : (B.filter fun (b : HeaderAnchored) => decide (S.FinalHeader k b)).length ≤
      ((List.range k).filter fun (j : Nat) => decide (S.slot k j = some .attacker)).length := by
    refine length_le_of_rel _ _ (fun (b : HeaderAnchored) (j : Nat) => ∃ i : Nat, (S.origins k)[i]? = some (b.hashBlockBitcoin, some j))
      (hBnd.filter _) (fun b hb => ?_) (fun b1 hb1 b2 hb2 j ⟨i1, h1⟩ ⟨i2, h2⟩ => ?_)
    · have hb' := List.mem_filter.mp hb
      have ⟨hbm, hbr, hbh, i, j, hi, ho⟩ := hBfacts b hb'.1
      have ⟨i0, hi0, hm0⟩ := of_decide_eq_true hb'.2
      have := hi.unique hI.anchoring.distinct hi0
      subst this
      have ⟨hjk, _, hatt⟩ := S.slot_of_header H hk hbm hbr ho hm0
      exact ⟨j, by simp [hjk, hatt hbh], i, ho⟩
    · have hb1' := hBfacts b1 (List.mem_filter.mp hb1).1
      have hb2' := hBfacts b2 (List.mem_filter.mp hb2).1
      exact S.origin_unique H hk hb1'.1 hb1'.2.1 hb2'.1 hb2'.2.1 h1 h2
  have hn : (B.filter fun (b : HeaderAnchored) => !decide (S.FinalHeader k b)).length ≤ 6 := by
    have := length_le_of_rel (B.filter fun (b : HeaderAnchored) => !decide (S.FinalHeader k b)) (List.range' ((S.history k).2 - 6) 6)
      (fun (b : HeaderAnchored) (i : Nat) => IndexOf (S.history k).1 b.hashBlockBitcoin i) (hBnd.filter _) (fun b hb => ?_)
      (fun b1 hb1 b2 hb2 i h1 h2 => ?_)
    · simpa using this
    · have hb' := List.mem_filter.mp hb
      have ⟨_, _, _, i, _, hi, _⟩ := hBfacts b hb'.1
      have hnf : ¬S.FinalHeader k b := by simpa using hb'.2
      have hlt := hi.lt
      have hle := hI.anchoring.lengthLe
      refine ⟨i, ?_, hi⟩
      have : ¬(i + 7 ≤ (S.history k).2) := fun h => hnf ⟨i, hi, h⟩
      simp only [List.mem_range'_1]
      omega
    · have hb1' := hBfacts b1 (List.mem_filter.mp hb1).1
      have hb2' := hBfacts b2 (List.mem_filter.mp hb2).1
      obtain ⟨hm1, hr1, _, i1, j1, hi1, ho1⟩ := hb1'
      obtain ⟨hm2, hr2, _, i2, j2, hi2, ho2⟩ := hb2'
      have e1 := hi1.unique hI.anchoring.distinct h1
      have e2 := hi2.unique hI.anchoring.distinct h2
      subst e1
      subst e2
      have hhash : b1.hashBlockBitcoin = b2.hashBlockBitcoin := by
        unfold IndexOf at h1 h2
        rw [h1] at h2
        simpa using h2
      have ho2' := ho2
      rw [ho1] at ho2'
      simp only [Option.some.injEq, Prod.mk.injEq] at ho2'
      obtain ⟨_, hj⟩ := ho2'
      subst hj
      exact S.origin_unique H hk hm1 hr1 hm2 hr2 ho1 ho2
  omega

end RaceSetting


theorem lineage_subset_of_mem {n : NodeForkChoice β σ} {x z : HeaderAnchored} (hz : z ∈ n.lineage x) :
    ∀ y ∈ n.lineage z, y ∈ n.lineage x := by
  obtain ⟨A, B, hAB⟩ := List.append_of_mem hz
  have := lineage_prefix n x A z B hAB
  intro y hy
  rw [this] at hy
  rw [hAB]
  simp only [List.mem_append, List.mem_cons] at hy ⊢
  rcases hy with h | h | h
  · exact Or.inl h
  · exact Or.inr (Or.inl h)
  · simp at h

theorem mem_lineage_of_height {n : NodeForkChoice β σ} {x z p : HeaderAnchored} (hz : z ∈ n.lineage x)
    (hp : p ∈ n.lineage x) (hh : p.height ≤ z.height) : p ∈ n.lineage z := by
  obtain ⟨A, B, hAB⟩ := List.append_of_mem hz
  have hlz := lineage_prefix n x A z B hAB
  rw [hlz]
  rw [hAB] at hp
  simp only [List.mem_append, List.mem_cons] at hp
  rcases hp with h | h | h
  · simp [h]
  · simp [h]
  · obtain ⟨B1, B2, hB⟩ := List.append_of_mem h
    have hAB' : n.lineage x = (A ++ z :: B1) ++ p :: B2 := by rw [hAB, hB]; simp
    have hlp := lineage_prefix n x _ p B2 hAB'
    have hzp : z ∈ n.lineage p := by rw [hlp]; simp
    have hnd := lineage_nodup n x
    rw [hAB, List.nodup_append] at hnd
    have hzB : z ∉ B := (List.nodup_cons.mp hnd.2.1).1
    have hne : z ≠ p := fun he => hzB (he ▸ h)
    have := (lineage_height n p z hzp).2 hne
    omega

theorem reversal_is_race (S : RaceSetting β σ)
    (hRoot : S.headerRoot.hashPrevious = none) (hRootHeight : S.headerRoot.height = 0)
    (hEvents : IsBitcoinStack S.headerRoot.hashBlockBitcoin (S.eventsBefore ++ S.eventsRace))
    (hAccept : ∀ (state : σ) (header : HeaderAnchored) (block : β), header.hash ∈ S.hashesHonest →
      ∃ stateNext, S.accept state header block = .ok stateNext)
    (hRejected : ∀ hash, EventForkChoice.blockBTokenRejected hash ∈ S.eventsBefore ++ S.eventsRace → hash ∉ S.hashesHonest)
    (hBlocks : ∀ k ≤ S.eventsRace.length, ∀ header ∈ (S.node k).headers, IsHonest S.hashesHonest (S.node k) header →
      S.FinalHeader k header → ((S.node k).findBlock header).isSome)
    (hDeep : ∀ k ≤ S.eventsRace.length, ∃ ancestor ∈ (S.node k).lineage (S.node k).tip,
      IsHonest S.hashesHonest (S.node k) ancestor ∧ (S.node k).tip.height ≤ ancestor.height + 2048)
    (payment : HeaderAnchored) (hPayment : payment ∈ (S.node 0).headers)
    (hPaymentHonest : IsHonest S.hashesHonest (S.node 0) payment)
    (k : Nat) (hk : k ≤ S.eventsRace.length) (countConfirmations : Nat)
    (hConfirmations : ∃ confirmations : List HeaderAnchored, confirmations.Nodup ∧
      countConfirmations ≤ confirmations.length ∧ ∀ header ∈ confirmations, header ∈ (S.node k).headers ∧
        IsHonest S.hashesHonest (S.node k) header ∧ payment.height < header.height ∧ S.FinalRace k header)
    (hReversed : ∀ header ∈ (S.node k).lineage (S.node k).tip, header.hash ≠ payment.hash) :
    ∃ state ∈ runRace (startRace (S.leadStartReversal payment)) (S.slots k), isReversal countConfirmations state := by
  have H : S.Hyp := ⟨hRoot, hRootHeight, hEvents, hAccept, hRejected, hDeep⟩
  have hI0 := S.inv_at hRoot hEvents 0
  have hIk := S.inv_at hRoot hEvents k
  have hhon := S.honest_count_le H hBlocks hk
  let M := max (RaceSetting.heightTallest (S.node 0).headers fun (x : HeaderAnchored) =>
    ¬IsHonest S.hashesHonest (S.node 0) x ∧ ∀ y ∈ (S.node 0).lineage x, y.hash ≠ payment.hash) (payment.height - 1)
  have htipb := S.tip_bound H hk M (fun z hz hq => by
    by_cases hzr : z = S.headerRoot
    · rw [hzr, hRootHeight]; omega
    · by_cases hzh : IsHonest S.hashesHonest (S.node k) z
      · have hzm := lineage_sub _ _ hIk.validated.1 z hz
        refine Nat.le_trans ?_ (Nat.le_max_right _ _)
        refine Classical.byContradiction fun hgt => ?_
        have ⟨hlz, hpz⟩ := lineage_positions hIk.tree hRootHeight z hzm
        have hpos := hpz payment.height (by omega)
        cases hy : ((S.node k).lineage z)[payment.height]? with
        | none => rw [hy] at hpos; cases hpos
        | some y =>
          have h1 := honest_hash hzh hy
          have h2 := honest_hash hPaymentHonest (lineage_getElem_self hI0.tree hRootHeight hPayment)
          rw [h1] at h2
          simp only [Option.some.injEq] at h2
          exact hReversed y (lineage_subset_of_mem hz y (List.mem_of_getElem? hy)) h2
      · rcases hq with h | h | ⟨i, hi⟩
        · exact absurd h hzr
        · exact absurd h hzh
        · have hzm := lineage_sub _ _ hIk.validated.1 z hz
          have ⟨hz0, hl0⟩ := S.origin_none H hk hzm hzr hi
          refine Nat.le_trans (le_heightTallest hz0 ⟨?_, ?_⟩) (Nat.le_max_left _ _)
          · unfold IsHonest at hzh ⊢
            rw [← hl0]
            exact hzh
          · intro y hy
            rw [← hl0] at hy
            exact hReversed y (lineage_subset_of_mem hz y hy))
  have ⟨t, ht, hlead, hcountH, _⟩ := runRace_last (startRace (S.leadStartReversal payment)) (S.slots k)
  have hcH := count_filterMap_eq (S.slot k) .honest (List.range k)
  have hcA := count_filterMap_eq (S.slot k) .attacker (List.range k)
  have hconf : countConfirmations ≤ ((List.range k).filter fun (j : Nat) => decide (S.slot k j = some .honest)).length := by
    obtain ⟨C, hCnd, hCl, hC⟩ := hConfirmations
    refine Nat.le_trans hCl (length_le_of_rel C _
      (fun (x : HeaderAnchored) (j : Nat) => ∃ i : Nat, (S.origins k)[i]? = some (x.hashBlockBitcoin, some j)) hCnd
      (fun x hx => ?_) (fun x1 hx1 x2 hx2 j ⟨i1, h1⟩ ⟨i2, h2⟩ => ?_))
    · have ⟨hxm, hxh, _, i, j, hi, hm⟩ := hC x hx
      have hxr := S.not_root_of_index H (S.indexOf_of_origin hi)
      have ⟨hjk, hhs, _⟩ := S.slot_of_header H hk hxm hxr hi hm
      exact ⟨j, by simp [hjk, hhs hxh], i, hi⟩
    · have hc1 := hC x1 hx1
      have hc2 := hC x2 hx2
      exact S.origin_unique H hk hc1.1 (S.not_root_of_index H (S.indexOf_of_origin h1)) hc2.1
        (S.not_root_of_index H (S.indexOf_of_origin h2)) h1 h2
  refine ⟨t, ht, ?_, ?_⟩
  · rw [hcountH]
    simp only [startRace]
    rw [RaceSetting.slots, hcH]
    omega
  · rw [hlead]
    simp only [startRace, RaceSetting.leadStartReversal]
    rw [RaceSetting.slots, hcH, hcA]
    have hM : M = max (RaceSetting.heightTallest (S.node 0).headers fun (x : HeaderAnchored) =>
      ¬IsHonest S.hashesHonest (S.node 0) x ∧ ∀ y ∈ (S.node 0).lineage x, y.hash ≠ payment.hash) (payment.height - 1) := rfl
    rw [← hM]
    omega

theorem forged_is_race (S : RaceSetting β σ)
    (hRoot : S.headerRoot.hashPrevious = none) (hRootHeight : S.headerRoot.height = 0)
    (hEvents : IsBitcoinStack S.headerRoot.hashBlockBitcoin (S.eventsBefore ++ S.eventsRace))
    (hAccept : ∀ (state : σ) (header : HeaderAnchored) (block : β), header.hash ∈ S.hashesHonest →
      ∃ stateNext, S.accept state header block = .ok stateNext)
    (hRejected : ∀ hash, EventForkChoice.blockBTokenRejected hash ∈ S.eventsBefore ++ S.eventsRace → hash ∉ S.hashesHonest)
    (hBlocks : ∀ k ≤ S.eventsRace.length, ∀ header ∈ (S.node k).headers, IsHonest S.hashesHonest (S.node k) header →
      S.FinalHeader k header → ((S.node k).findBlock header).isSome)
    (hDeep : ∀ k ≤ S.eventsRace.length, ∃ ancestor ∈ (S.node k).lineage (S.node k).tip,
      IsHonest S.hashesHonest (S.node k) ancestor ∧ (S.node k).tip.height ≤ ancestor.height + 2048)
    (payment : HeaderAnchored) (hPayment : payment ∈ (S.node 0).headers)
    (hPaymentForged : ¬IsHonest S.hashesHonest (S.node 0) payment)
    (k : Nat) (hk : k ≤ S.eventsRace.length) (countConfirmations : Nat)
    (hTip : payment ∈ (S.node k).lineage (S.node k).tip)
    (hPaymentForgedNow : ¬IsHonest S.hashesHonest (S.node k) payment)
    (hConfirmations : ∃ confirmations : List HeaderAnchored, confirmations.Nodup ∧
      countConfirmations ≤ confirmations.length ∧ ∀ header ∈ confirmations,
        header ∈ (S.node k).lineage (S.node k).tip ∧ payment.height < header.height ∧ S.FinalRace k header) :
    ∃ state ∈ runRace (startRace S.leadStartForged) (S.slots k), isForged countConfirmations state := by
  have H : S.Hyp := ⟨hRoot, hRootHeight, hEvents, hAccept, hRejected, hDeep⟩
  have hIk := S.inv_at hRoot hEvents k
  have hhon := S.honest_count_le H hBlocks hk
  let M := RaceSetting.heightTallest (S.node 0).headers fun (x : HeaderAnchored) => ¬IsHonest S.hashesHonest (S.node 0) x
  have hPM : payment.height ≤ M := le_heightTallest hPayment hPaymentForged
  have htipb := S.tip_bound H hk M (fun z hz hq => by
    by_cases hzr : z = S.headerRoot
    · rw [hzr, hRootHeight]; omega
    · by_cases hzh : IsHonest S.hashesHonest (S.node k) z
      · refine Nat.le_trans ?_ hPM
        refine Classical.byContradiction fun hgt => ?_
        exact hPaymentForgedNow (honest_of_mem_lineage hzh (mem_lineage_of_height hz hTip (by omega)))
      · rcases hq with h | h | ⟨i, hi⟩
        · exact absurd h hzr
        · exact absurd h hzh
        · have hzm := lineage_sub _ _ hIk.validated.1 z hz
          have ⟨hz0, hl0⟩ := S.origin_none H hk hzm hzr hi
          refine le_heightTallest hz0 ?_
          unfold IsHonest at hzh ⊢
          rw [← hl0]
          exact hzh)
  have ⟨t, ht, hlead, _, hcountA⟩ := runRace_last (startRace S.leadStartForged) (S.slots k)
  have hcH := count_filterMap_eq (S.slot k) .honest (List.range k)
  have hcA := count_filterMap_eq (S.slot k) .attacker (List.range k)
  have hconf : countConfirmations ≤ ((List.range k).filter fun (j : Nat) => decide (S.slot k j = some .attacker)).length := by
    obtain ⟨C, hCnd, hCl, hC⟩ := hConfirmations
    refine Nat.le_trans hCl (length_le_of_rel C _
      (fun (x : HeaderAnchored) (j : Nat) => ∃ i : Nat, (S.origins k)[i]? = some (x.hashBlockBitcoin, some j)) hCnd
      (fun x hx => ?_) (fun x1 hx1 x2 hx2 j ⟨i1, h1⟩ ⟨i2, h2⟩ => ?_))
    · have ⟨hxl, hxp, i, j, hi, hm⟩ := hC x hx
      have hxm := lineage_sub _ _ hIk.validated.1 x hxl
      have hxr := S.not_root_of_index H (S.indexOf_of_origin hi)
      have hxh : ¬IsHonest S.hashesHonest (S.node k) x := fun h =>
        hPaymentForgedNow (honest_of_mem_lineage h (mem_lineage_of_height hxl hTip (by omega)))
      have ⟨hjk, _, has⟩ := S.slot_of_header H hk hxm hxr hi hm
      exact ⟨j, by simp [hjk, has hxh], i, hi⟩
    · have hc1 := lineage_sub _ _ hIk.validated.1 x1 (hC x1 hx1).1
      have hc2 := lineage_sub _ _ hIk.validated.1 x2 (hC x2 hx2).1
      exact S.origin_unique H hk hc1 (S.not_root_of_index H (S.indexOf_of_origin h1)) hc2
        (S.not_root_of_index H (S.indexOf_of_origin h2)) h1 h2
  refine ⟨t, ht, ?_, ?_⟩
  · rw [hcountA]
    simp only [startRace]
    rw [RaceSetting.slots, hcA]
    omega
  · rw [hlead]
    simp only [startRace, RaceSetting.leadStartForged]
    rw [RaceSetting.slots, hcH, hcA]
    have hM : M = RaceSetting.heightTallest (S.node 0).headers fun (x : HeaderAnchored) =>
      ¬IsHonest S.hashesHonest (S.node 0) x := rfl
    rw [← hM]
    omega

end NodeForkChoice

end BTokenModel
