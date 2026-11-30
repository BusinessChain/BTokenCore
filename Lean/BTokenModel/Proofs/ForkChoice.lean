import BTokenModel.ForkChoice

namespace BTokenModel

namespace NodeForkChoice

variable {β σ : Type}

theorem bytesEqual_eq (a b : ByteArray) : bytesEqual a b = decide (a = b) := by
  cases a with | mk d1 => cases b with | mk d2 =>
  by_cases h : d1 = d2 <;> simp [bytesEqual, h]

theorem eq_of_hash_eq : ∀ {L : List HeaderAnchored} {x y : HeaderAnchored},
    (L.map HeaderAnchored.hash).Nodup → x ∈ L → y ∈ L → x.hash = y.hash → x = y
  | [], _, _, _, hx, _, _ => by simp at hx
  | a :: L, x, y, hu, hx, hy, h => by
    rw [List.map_cons, List.nodup_cons] at hu
    simp only [List.mem_cons] at hx hy
    rcases hx with rfl | hx <;> rcases hy with rfl | hy
    · rfl
    · exact absurd (List.mem_map.mpr ⟨y, hy, h.symm⟩) hu.1
    · exact absurd (List.mem_map.mpr ⟨x, hx, h⟩) hu.1
    · exact eq_of_hash_eq hu.2 hx hy h

theorem findHeader_some {n : NodeForkChoice β σ} {hash : ByteArray} {h : HeaderAnchored}
    (hf : n.findHeader hash = some h) : h ∈ n.headers ∧ h.hash = hash := by
  refine ⟨List.mem_of_find?_eq_some hf, ?_⟩
  have := List.find?_some hf
  simpa [bytesEqual_eq] using this

theorem findHeader_of_mem {n : NodeForkChoice β σ} {h : HeaderAnchored}
    (hu : (n.headers.map HeaderAnchored.hash).Nodup) (hh : h ∈ n.headers) : n.findHeader h.hash = some h := by
  cases hf : n.findHeader h.hash with
  | none =>
    unfold findHeader at hf
    rw [List.find?_eq_none] at hf
    exact absurd (by simp [bytesEqual_eq]) (hf h hh)
  | some y =>
    have ⟨hy, hyh⟩ := findHeader_some hf
    rw [eq_of_hash_eq hu hy hh hyh]

theorem findHeader_none {n : NodeForkChoice β σ} {hash : ByteArray}
    (hf : n.findHeader hash = none) : ∀ h ∈ n.headers, h.hash ≠ hash := by
  unfold findHeader at hf
  rw [List.find?_eq_none] at hf
  intro h hh he
  exact hf h hh (by simp [bytesEqual_eq, he])

theorem findPrevious_some {n : NodeForkChoice β σ} {h p : HeaderAnchored}
    (hf : n.findPrevious h = some p) : p ∈ n.headers ∧ h.hashPrevious = some p.hash := by
  unfold findPrevious at hf
  cases hp : h.hashPrevious with
  | none => simp [hp] at hf
  | some x =>
    rw [hp] at hf
    have hf' : n.findHeader x = some p := by simpa using hf
    have ⟨hm, he⟩ := findHeader_some hf'
    exact ⟨hm, by rw [he]⟩

theorem findPrevious_of_mem {n : NodeForkChoice β σ} {h p : HeaderAnchored}
    (hu : (n.headers.map HeaderAnchored.hash).Nodup) (hp : p ∈ n.headers) (he : h.hashPrevious = some p.hash) :
    n.findPrevious h = some p := by
  unfold findPrevious
  rw [he]
  exact findHeader_of_mem hu hp

def lineage (n : NodeForkChoice β σ) (header : HeaderAnchored) : List HeaderAnchored :=
  match n.findPrevious header with
  | some previous => if _hlt : previous.height < header.height then lineage n previous ++ [header] else [header]
  | none => [header]
termination_by header.height

theorem lineage_cases (n : NodeForkChoice β σ) (x : HeaderAnchored) :
    n.lineage x = [x] ∨ ∃ p, n.findPrevious x = some p ∧ p.height < x.height ∧ n.lineage x = n.lineage p ++ [x] := by
  rw [lineage]
  split
  · rename_i p hp
    split
    · exact Or.inr ⟨p, hp, by assumption, rfl⟩
    · exact Or.inl rfl
  · exact Or.inl rfl

theorem lineage_some {n : NodeForkChoice β σ} {x p : HeaderAnchored} (hp : n.findPrevious x = some p)
    (hlt : p.height < x.height) : n.lineage x = n.lineage p ++ [x] := by
  rw [lineage]
  simp [hp, hlt]

theorem lineage_none {n : NodeForkChoice β σ} {x : HeaderAnchored} (hp : n.findPrevious x = none) :
    n.lineage x = [x] := by
  rw [lineage]
  simp [hp]

theorem lineage_induct (n : NodeForkChoice β σ) (P : HeaderAnchored → Prop)
    (base : ∀ x, n.lineage x = [x] → P x)
    (step : ∀ x p, n.findPrevious x = some p → p.height < x.height → n.lineage x = n.lineage p ++ [x] → P p → P x) :
    ∀ x, P x := by
  intro x
  rcases lineage_cases n x with h | ⟨p, hp, hlt, h⟩
  · exact base x h
  · exact step x p hp hlt h (lineage_induct n P base step p)
termination_by x => x.height

theorem lineage_last (n : NodeForkChoice β σ) (x : HeaderAnchored) : ∃ A, n.lineage x = A ++ [x] := by
  rcases lineage_cases n x with h | ⟨p, _, _, h⟩
  · exact ⟨[], h⟩
  · exact ⟨_, h⟩

theorem mem_lineage_self (n : NodeForkChoice β σ) (x : HeaderAnchored) : x ∈ n.lineage x := by
  have ⟨A, h⟩ := lineage_last n x
  rw [h]; simp

theorem lineage_sub (n : NodeForkChoice β σ) : ∀ x, x ∈ n.headers → ∀ y ∈ n.lineage x, y ∈ n.headers := by
  apply lineage_induct n
  · intro x h hx y hy
    rw [h] at hy
    simp at hy
    rw [hy]; exact hx
  · intro x p hp _ h ih hx y hy
    rw [h] at hy
    rcases List.mem_append.mp hy with hy | hy
    · exact ih (findPrevious_some hp).1 y hy
    · simp at hy; rw [hy]; exact hx

theorem lineage_height (n : NodeForkChoice β σ) : ∀ x, ∀ y ∈ n.lineage x, y.height ≤ x.height ∧ (y ≠ x → y.height < x.height) := by
  apply lineage_induct n
  · intro x h y hy
    rw [h] at hy
    simp at hy
    subst hy
    exact ⟨Nat.le_refl _, fun h => absurd rfl h⟩
  · intro x p _ hlt h ih y hy
    rw [h] at hy
    rcases List.mem_append.mp hy with hy | hy
    · have := (ih y hy).1
      exact ⟨by omega, fun _ => by omega⟩
    · simp at hy
      subst hy
      exact ⟨Nat.le_refl _, fun h => absurd rfl h⟩

theorem lineage_nodup (n : NodeForkChoice β σ) : ∀ x, (n.lineage x).Nodup := by
  apply lineage_induct n
  · intro x h
    rw [h]; simp
  · intro x p _ hlt h ih
    rw [h, List.nodup_append]
    refine ⟨ih, by simp, ?_⟩
    intro a ha b hb
    simp at hb
    subst hb
    have := (lineage_height n p a ha).1
    intro he; subst he; omega

theorem lineage_prefix (n : NodeForkChoice β σ) : ∀ x A y B, n.lineage x = A ++ y :: B → n.lineage y = A ++ [y] := by
  apply lineage_induct n
  · intro x h A y B hl
    rw [h] at hl
    cases A with
    | nil =>
      simp at hl
      obtain ⟨rfl, rfl⟩ := hl
      rw [h]; rfl
    | cons a A =>
      simp at hl
  · intro x p _ _ h ih A y B hl
    rw [h] at hl
    rcases List.eq_nil_or_concat B with rfl | ⟨B, c, rfl⟩
    · have := List.append_inj' hl rfl
      simp at this
      obtain ⟨h1, rfl⟩ := this
      rw [h, h1]
    · have : n.lineage p ++ [x] = (A ++ y :: B) ++ [c] := by rw [hl]; simp
      have := List.append_inj' this rfl
      exact ih A y B this.1

structure Tree (headerRoot : HeaderAnchored) (n : NodeForkChoice β σ) : Prop where
  unique : (n.headers.map HeaderAnchored.hash).Nodup
  rootOnly : ∀ h ∈ n.headers, h.hashPrevious = none → h = headerRoot
  linked : ∀ h ∈ n.headers, ∀ hash, h.hashPrevious = some hash → ∃ p ∈ n.headers, p.hash = hash ∧ p.height + 1 = h.height
  aboveRoot : ∀ h ∈ n.headers, headerRoot.height ≤ h.height

theorem Tree.previous {r : HeaderAnchored} {n : NodeForkChoice β σ} (ht : Tree r n) {x p : HeaderAnchored}
    (hx : x ∈ n.headers) (hp : n.findPrevious x = some p) : p.height + 1 = x.height := by
  have ⟨hpm, he⟩ := findPrevious_some hp
  have ⟨q, hq, hqh, hqe⟩ := ht.linked x hx p.hash he
  rw [← eq_of_hash_eq ht.unique hq hpm hqh]
  exact hqe

theorem Tree.parent {r : HeaderAnchored} {n : NodeForkChoice β σ} (ht : Tree r n) {x : HeaderAnchored}
    (hx : x ∈ n.headers) (hr : x ≠ r) :
    ∃ p, p ∈ n.headers ∧ n.findPrevious x = some p ∧ p.height + 1 = x.height ∧ n.lineage x = n.lineage p ++ [x] := by
  cases hh : x.hashPrevious with
  | none => exact absurd (ht.rootOnly x hx hh) hr
  | some hash =>
    have ⟨p, hp, hph, hpe⟩ := ht.linked x hx hash hh
    have hf : n.findPrevious x = some p := findPrevious_of_mem ht.unique hp (by rw [hh, hph])
    exact ⟨p, hp, hf, hpe, lineage_some hf (by omega)⟩

theorem walk_eq {n : NodeForkChoice β σ} (hfall : ∀ x ∈ n.headers, ∀ p, n.findPrevious x = some p → p.height < x.height) :
    ∀ fuel x acc, x ∈ n.headers → (n.lineage x).length ≤ fuel → getAncestors.walk n fuel x acc = n.lineage x ++ acc
  | 0, x, acc, _, hl => by
    have := List.length_pos_of_mem (mem_lineage_self n x)
    omega
  | fuel + 1, x, acc, hx, hl => by
    cases hp : n.findPrevious x with
    | none =>
      simp only [getAncestors.walk, hp]
      rw [lineage_none hp]; simp
    | some p =>
      simp only [getAncestors.walk, hp]
      have hlt := hfall x hx p hp
      rw [lineage_some hp hlt] at hl ⊢
      simp at hl
      rw [walk_eq hfall fuel p (x :: acc) (findPrevious_some hp).1 (by omega)]
      simp

theorem getAncestors_eq {r : HeaderAnchored} {n : NodeForkChoice β σ} (ht : Tree r n) {x : HeaderAnchored}
    (hx : x ∈ n.headers) : n.getAncestors x = n.lineage x := by
  unfold getAncestors
  have hlen := List.Nodup.length_le_of_subset (lineage_nodup n x) (fun y hy => lineage_sub n x hx y hy)
  rw [walk_eq (fun y hy p hp => by have := ht.previous hy hp; omega) _ x [] hx (by omega)]
  simp

theorem isAncestorOfTip_iff {r : HeaderAnchored} {n : NodeForkChoice β σ} (ht : Tree r n) (htip : n.tip ∈ n.headers)
    (h : HeaderAnchored) : n.isAncestorOfTip h = true ↔ ∃ a ∈ n.lineage n.tip, a.hash = h.hash := by
  unfold isAncestorOfTip
  rw [getAncestors_eq ht htip]
  simp [bytesEqual_eq]

theorem getPathFromBase_of_lineage {r : HeaderAnchored} {n : NodeForkChoice β σ} (ht : Tree r n) {x : HeaderAnchored}
    (hx : x ∈ n.headers) {A B : List HeaderAnchored} (hl : n.lineage x = A ++ n.base :: B) :
    n.getPathFromBase x = some B := by
  unfold getPathFromBase
  rw [getAncestors_eq ht hx, hl]
  have hnd := lineage_nodup n x
  rw [hl, List.nodup_append] at hnd
  have hsub := lineage_sub n x hx
  rw [hl] at hsub
  have hbase : n.base ∈ n.headers := hsub n.base (by simp)
  rw [List.dropWhile_append_of_pos]
  · simp [bytesEqual_eq]
  · intro a ha
    have hne : a.hash ≠ n.base.hash := by
      intro he
      have := eq_of_hash_eq ht.unique (hsub a (by simp [ha])) hbase he
      subst this
      exact hnd.2.2 _ ha _ (by simp) rfl
    simp [bytesEqual_eq, hne]

theorem dropWhile_eq_cons {α : Type} (p : α → Bool) : ∀ (l : List α) (y : α) (B : List α),
    l.dropWhile p = y :: B → ∃ A, l = A ++ y :: B ∧ p y = false
  | [], _, _, h => by simp at h
  | a :: l, y, B, h => by
    by_cases hp : p a
    · rw [List.dropWhile_cons_of_pos hp] at h
      have ⟨A, hA, hy⟩ := dropWhile_eq_cons p l y B h
      exact ⟨a :: A, by rw [hA]; rfl, hy⟩
    · rw [List.dropWhile_cons_of_neg hp] at h
      simp at h
      obtain ⟨rfl, rfl⟩ := h
      exact ⟨[], rfl, by simpa using hp⟩

theorem lineage_of_getPathFromBase {r : HeaderAnchored} {n : NodeForkChoice β σ} (ht : Tree r n) {x : HeaderAnchored}
    (hx : x ∈ n.headers) (hbase : n.base ∈ n.headers) {B : List HeaderAnchored} (hp : n.getPathFromBase x = some B) :
    ∃ A, n.lineage x = A ++ n.base :: B := by
  unfold getPathFromBase at hp
  rw [getAncestors_eq ht hx] at hp
  split at hp
  · rename_i y path heq
    simp at hp
    subst hp
    have ⟨A, hA, hy⟩ := dropWhile_eq_cons _ _ y _ heq
    have hym : y ∈ n.headers := lineage_sub n x hx y (by rw [hA]; simp)
    simp [bytesEqual_eq] at hy
    rw [eq_of_hash_eq ht.unique hym hbase hy] at hA
    exact ⟨A, hA⟩
  · simp at hp

inductive Desc (L : List HeaderAnchored) (hash : ByteArray) : HeaderAnchored → Prop
  | self {x : HeaderAnchored} : x.hash = hash → Desc L hash x
  | child {x p : HeaderAnchored} : Desc L hash p → p ∈ L → x.hashPrevious = some p.hash → Desc L hash x

theorem desc_lineage {r : HeaderAnchored} {n : NodeForkChoice β σ} (ht : Tree r n) {hash : ByteArray} {x : HeaderAnchored}
    (hd : Desc n.headers hash x) (hx : x ∈ n.headers) : ∃ y ∈ n.lineage x, y.hash = hash := by
  induction hd with
  | self he => exact ⟨_, mem_lineage_self n _, he⟩
  | @child x p _ hp he ih =>
    have hf : n.findPrevious x = some p := findPrevious_of_mem ht.unique hp he
    have hh := ht.previous hx hf
    have ⟨y, hy, hyh⟩ := ih hp
    rw [lineage_some hf (by omega)]
    exact ⟨y, by simp [hy], hyh⟩

def Removed (hashes : List ByteArray) (c : HeaderAnchored) : Prop :=
  c.hash ∈ hashes ∨ ∃ z ∈ hashes, c.hashPrevious = some z

theorem isRemoved_iff (hashes : List ByteArray) (c : HeaderAnchored) :
    (hashes.any fun (hash : ByteArray) => bytesEqual hash c.hash || c.hashPrevious.any (bytesEqual hash)) = true ↔
      Removed hashes c := by
  unfold Removed
  cases hc : c.hashPrevious with
  | none =>
    simp only [List.any_eq_true, Option.any_none, Bool.or_false, bytesEqual_eq, decide_eq_true_eq]
    constructor
    · rintro ⟨z, hz, h⟩
      exact Or.inl (h ▸ hz)
    · rintro (h | ⟨z, _, h⟩)
      · exact ⟨_, h, rfl⟩
      · exact absurd h (by simp)
  | some b =>
    simp only [List.any_eq_true, Bool.or_eq_true, Option.any_some, bytesEqual_eq, decide_eq_true_eq, Option.some.injEq]
    constructor
    · rintro ⟨z, hz, h | h⟩
      · exact Or.inl (h ▸ hz)
      · exact Or.inr ⟨z, hz, h.symm⟩
    · rintro (h | ⟨z, hz, h⟩)
      · exact ⟨c.hash, h, Or.inl rfl⟩
      · exact ⟨z, hz, Or.inr h.symm⟩

def Marked (L : List HeaderAnchored) (hash : ByteArray) (z : ByteArray) : Prop :=
  z = hash ∨ ∃ y ∈ L, y.hash = z ∧ Desc L hash y

theorem desc_of_removed {L : List HeaderAnchored} {hash : ByteArray}
    (hu : (L.map HeaderAnchored.hash).Nodup)
    (hl : ∀ h ∈ L, ∀ z, h.hashPrevious = some z → ∃ p ∈ L, p.hash = z)
    {hashes : List ByteArray} (hm : ∀ z ∈ hashes, Marked L hash z) {x : HeaderAnchored} (hx : x ∈ L)
    (hr : Removed hashes x) : Desc L hash x := by
  rcases hr with hr | ⟨z, hz, he⟩
  · rcases hm _ hr with h | ⟨y, hy, hyh, hyd⟩
    · exact Desc.self h
    · rw [eq_of_hash_eq hu hx hy hyh.symm]; exact hyd
  · have ⟨p, hp, hph⟩ := hl x hx z he
    have hpd : Desc L hash p := by
      rcases hm z hz with h | ⟨y, hy, hyh, hyd⟩
      · exact Desc.self (hph.trans h)
      · rw [eq_of_hash_eq hu hp hy (hph.trans hyh.symm)]; exact hyd
    exact Desc.child hpd hp (by rw [he, hph])

structure Collecting (L : List HeaderAnchored) (hash : ByteArray) (hashes : List ByteArray) (cur : List HeaderAnchored) : Prop where
  sub : cur.Sublist L
  marked : ∀ z ∈ hashes, Marked L hash z
  recorded : ∀ x ∈ L, x ∉ cur → x.hash ∈ hashes
  desc : ∀ x ∈ L, x ∉ cur → Desc L hash x
  target : hash ∈ hashes

def isRemovedFn (hashes : List ByteArray) (candidate : HeaderAnchored) : Bool :=
  hashes.any fun (hash : ByteArray) => bytesEqual hash candidate.hash || candidate.hashPrevious.any (bytesEqual hash)

theorem collect_succ (fuel : Nat) (hashes : List ByteArray) (cur : List HeaderAnchored) :
    cutOff.collect (fuel + 1) hashes cur =
      if cur.any (isRemovedFn hashes) then
        cutOff.collect fuel (hashes ++ (cur.filter (isRemovedFn hashes)).map HeaderAnchored.hash)
          (cur.filter fun (c : HeaderAnchored) => !isRemovedFn hashes c)
      else cur := rfl

theorem collect_spec {L : List HeaderAnchored} {hash : ByteArray}
    (hu : (L.map HeaderAnchored.hash).Nodup)
    (hl : ∀ h ∈ L, ∀ z, h.hashPrevious = some z → ∃ p ∈ L, p.hash = z) :
    ∀ fuel hashes cur, cur.length ≤ fuel → Collecting L hash hashes cur →
      ∃ hashes', Collecting L hash hashes' (cutOff.collect fuel hashes cur) ∧
        ∀ x ∈ cutOff.collect fuel hashes cur, ¬ Removed hashes' x
  | 0, hashes, cur, hlen, hc => by
    have : cur = [] := List.eq_nil_of_length_eq_zero (by omega)
    subst this
    exact ⟨hashes, by simpa [cutOff.collect] using hc, by simp [cutOff.collect]⟩
  | fuel + 1, hashes, cur, hlen, hc => by
    rw [collect_succ]
    have hiff : ∀ c, isRemovedFn hashes c = true ↔ Removed hashes c := fun c => isRemoved_iff hashes c
    split
    · rename_i hany
      have ⟨w, hw, hwr⟩ := List.any_eq_true.mp hany
      have hsub : (cur.filter fun c => !isRemovedFn hashes c).Sublist cur := List.filter_sublist
      have hlt : (cur.filter fun c => !isRemovedFn hashes c).length < cur.length := by
        rcases Nat.lt_or_ge (cur.filter fun c => !isRemovedFn hashes c).length cur.length with h | h
        · exact h
        · have := hsub.eq_of_length (Nat.le_antisymm hsub.length_le h)
          have hw' : w ∈ cur.filter fun c => !isRemovedFn hashes c := by rw [this]; exact hw
          simp [hwr] at hw'
      apply collect_spec hu hl fuel _ _ (by omega)
      have hdesc : ∀ x ∈ cur, isRemovedFn hashes x = true → Desc L hash x := fun x hx hr =>
        desc_of_removed hu hl hc.marked (hc.sub.subset hx) ((hiff x).mp hr)
      have hrem : ∀ x ∈ cur, x ∉ cur.filter (fun c => !isRemovedFn hashes c) → isRemovedFn hashes x = true := by
        intro x hxc hn
        cases h : isRemovedFn hashes x
        · exact absurd (List.mem_filter.mpr ⟨hxc, by simp [h]⟩) hn
        · rfl
      refine ⟨hsub.trans hc.sub, ?_, ?_, ?_, by simp [hc.target]⟩
      · intro z hz
        rcases List.mem_append.mp hz with hz | hz
        · exact hc.marked z hz
        · simp only [List.mem_map, List.mem_filter] at hz
          obtain ⟨x, ⟨hx, hxr⟩, rfl⟩ := hz
          exact Or.inr ⟨x, hc.sub.subset hx, rfl, hdesc x hx hxr⟩
      · intro x hx hn
        by_cases hxc : x ∈ cur
        · exact List.mem_append_right _ (List.mem_map.mpr ⟨x, List.mem_filter.mpr ⟨hxc, hrem x hxc hn⟩, rfl⟩)
        · exact List.mem_append_left _ (hc.recorded x hx hxc)
      · intro x hx hn
        by_cases hxc : x ∈ cur
        · exact hdesc x hxc (hrem x hxc hn)
        · exact hc.desc x hx hxc
    · rename_i hany
      refine ⟨hashes, hc, fun x hx hr => hany ?_⟩
      exact List.any_eq_true.mpr ⟨x, hx, (hiff x).mpr hr⟩

theorem cutOff_spec {r : HeaderAnchored} {n : NodeForkChoice β σ} (ht : Tree r n) (H : HeaderAnchored) :
    (n.cutOff H).headers.Sublist n.headers ∧
    (∀ x ∈ n.headers, ¬ Desc n.headers H.hash x → x ∈ (n.cutOff H).headers) ∧
    (∀ x ∈ (n.cutOff H).headers, ∀ p ∈ n.headers, x.hashPrevious = some p.hash → p ∈ (n.cutOff H).headers) ∧
    (∀ x ∈ (n.cutOff H).headers, x.hash ≠ H.hash) := by
  have hl : ∀ h ∈ n.headers, ∀ z, h.hashPrevious = some z → ∃ p ∈ n.headers, p.hash = z := fun h hh z hz =>
    let ⟨p, hp, hph, _⟩ := ht.linked h hh z hz
    ⟨p, hp, hph⟩
  have ⟨hs, hc, hn⟩ := collect_spec (hash := H.hash) ht.unique hl n.headers.length [H.hash] n.headers (Nat.le_refl _)
    ⟨List.Sublist.refl _, by simp [Marked], fun _ hx hn => absurd hx hn, fun _ hx hn => absurd hx hn, by simp⟩
  have he : (n.cutOff H).headers = cutOff.collect n.headers.length [H.hash] n.headers := rfl
  rw [he]
  refine ⟨hc.sub, ?_, ?_, ?_⟩
  · intro x hx hd
    exact Classical.byContradiction fun hm => hd (hc.desc x hx hm)
  · intro x hx p hp he
    exact Classical.byContradiction fun hm => hn x hx (Or.inr ⟨p.hash, hc.recorded p hp hm, he⟩)
  · intro x hx he
    exact hn x hx (Or.inl (he ▸ hc.target))

theorem find?_filter_of {α : Type} (l : List α) (p q : α → Bool) (h : ∀ a, p a = true → q a = true) :
    (l.filter q).find? p = l.find? p := by
  induction l with
  | nil => rfl
  | cons a l ih =>
    by_cases hq : q a
    · simp [hq, List.find?_cons, ih]
    · have hp : p a = false := by
        cases hp : p a
        · rfl
        · exact absurd (h a hp) hq
      simp [hq, hp, ih]

theorem cutOff_findBlock {r : HeaderAnchored} {n : NodeForkChoice β σ} (_ht : Tree r n) (H : HeaderAnchored)
    {x : HeaderAnchored} (hx : x ∈ (n.cutOff H).headers) : (n.cutOff H).findBlock x = n.findBlock x := by
  unfold findBlock
  have hb : (n.cutOff H).blocks = n.blocks.filter fun (entry : ByteArray × β) =>
      (n.cutOff H).headers.any fun (remaining : HeaderAnchored) => bytesEqual remaining.hash entry.1 := rfl
  rw [hb, find?_filter_of]
  intro e he
  simp only [bytesEqual_eq, decide_eq_true_eq] at he
  exact List.any_eq_true.mpr ⟨x, hx, by simp [bytesEqual_eq, he]⟩

structure Shrinks (n n' : NodeForkChoice β σ) : Prop where
  sub : n'.headers.Sublist n.headers
  closed : ∀ x ∈ n'.headers, ∀ p ∈ n.headers, x.hashPrevious = some p.hash → p ∈ n'.headers
  blocks : ∀ x ∈ n'.headers, n'.findBlock x = n.findBlock x

theorem Shrinks.refl (n : NodeForkChoice β σ) : Shrinks n n :=
  ⟨List.Sublist.refl _, fun _ _ _ hp _ => hp, fun _ _ => rfl⟩

theorem Shrinks.trans {n1 n2 n3 : NodeForkChoice β σ} (h12 : Shrinks n1 n2) (h23 : Shrinks n2 n3) : Shrinks n1 n3 :=
  ⟨h23.sub.trans h12.sub,
    fun x hx p hp he => h23.closed x hx p (h12.closed x (h23.sub.subset hx) p hp he) he,
    fun x hx => (h23.blocks x hx).trans (h12.blocks x (h23.sub.subset hx))⟩

theorem shrinks_cutOff {r : HeaderAnchored} {n : NodeForkChoice β σ} (ht : Tree r n) (H : HeaderAnchored) :
    Shrinks n (n.cutOff H) :=
  have ⟨hs, _, hc, _⟩ := cutOff_spec ht H
  ⟨hs, hc, fun _ hx => cutOff_findBlock ht H hx⟩

theorem Shrinks.tree {r : HeaderAnchored} {n n' : NodeForkChoice β σ} (ht : Tree r n) (hs : Shrinks n n') : Tree r n' where
  unique := (hs.sub.map HeaderAnchored.hash).nodup ht.unique
  rootOnly := fun h hh he => ht.rootOnly h (hs.sub.subset hh) he
  linked := fun h hh z hz => by
    have ⟨p, hp, hph, hpe⟩ := ht.linked h (hs.sub.subset hh) z hz
    exact ⟨p, hs.closed h hh p hp (hph ▸ hz), hph, hpe⟩
  aboveRoot := fun h hh => ht.aboveRoot h (hs.sub.subset hh)

theorem Shrinks.lineage {r : HeaderAnchored} {n n' : NodeForkChoice β σ} (ht : Tree r n) (hs : Shrinks n n') :
    ∀ x, x ∈ n'.headers → n'.lineage x = n.lineage x := by
  have ht' := hs.tree ht
  apply lineage_induct n
  · intro x h hx
    cases hp : n'.findPrevious x with
    | none => rw [lineage_none hp, h]
    | some p =>
      have ⟨hpm, he⟩ := findPrevious_some hp
      have hh := ht'.previous hx hp
      have hf : n.findPrevious x = some p := findPrevious_of_mem ht.unique (hs.sub.subset hpm) he
      rw [lineage_some hf (by omega)] at h
      have h2 : n.lineage p ++ [x] = [] ++ [x] := h
      have h3 := (List.append_inj' h2 rfl).1
      have := mem_lineage_self n p
      rw [h3] at this
      simp at this
  · intro x p hp hlt h ih hx
    have ⟨hpm, he⟩ := findPrevious_some hp
    have hpm' := hs.closed x hx p hpm he
    rw [lineage_some (findPrevious_of_mem ht'.unique hpm' he) hlt, h, ih hpm']

def Accepts (n : NodeForkChoice β σ) (accept : σ → HeaderAnchored → β → Except String σ) :
    σ → List HeaderAnchored → σ → Prop
  | state, [], stateEnd => stateEnd = state
  | state, header :: rest, stateEnd => ∃ block stateNext, n.findBlock header = some block ∧
      accept state header block = .ok stateNext ∧ Accepts n accept stateNext rest stateEnd

theorem Accepts.congr {n n' : NodeForkChoice β σ} {accept : σ → HeaderAnchored → β → Except String σ} :
    ∀ {state stateEnd : σ} {path : List HeaderAnchored}, (∀ x ∈ path, n'.findBlock x = n.findBlock x) →
      Accepts n accept state path stateEnd → Accepts n' accept state path stateEnd
  | _, _, [], _, h => h
  | _, _, x :: path, hb, ⟨block, stateNext, hf, ha, hr⟩ =>
    ⟨block, stateNext, by rw [hb x (by simp)]; exact hf, ha,
      Accepts.congr (fun y hy => hb y (by simp [hy])) hr⟩

theorem Accepts.append {n : NodeForkChoice β σ} {accept : σ → HeaderAnchored → β → Except String σ} :
    ∀ {state stateEnd : σ} {l1 l2 : List HeaderAnchored},
      Accepts n accept state (l1 ++ l2) stateEnd ↔ ∃ stateMid, Accepts n accept state l1 stateMid ∧ Accepts n accept stateMid l2 stateEnd
  | state, stateEnd, [], l2 => by simp [Accepts]
  | state, stateEnd, x :: l1, l2 => by
    simp only [List.cons_append, Accepts]
    constructor
    · rintro ⟨block, stateNext, hf, ha, hr⟩
      have ⟨m, h1, h2⟩ := (Accepts.append (l1 := l1) (l2 := l2)).mp hr
      exact ⟨m, ⟨block, stateNext, hf, ha, h1⟩, h2⟩
    · rintro ⟨m, ⟨block, stateNext, hf, ha, h1⟩, h2⟩
      exact ⟨block, stateNext, hf, ha, (Accepts.append (l1 := l1) (l2 := l2)).mpr ⟨m, h1, h2⟩⟩

def Validated (n : NodeForkChoice β σ) (accept : σ → HeaderAnchored → β → Except String σ) : Prop :=
  n.tip ∈ n.headers ∧ ∃ A path stateTip, n.lineage n.tip = A ++ n.base :: path ∧ Accepts n accept n.stateBase path stateTip

theorem Validated.base_mem {n : NodeForkChoice β σ} {accept : σ → HeaderAnchored → β → Except String σ}
    (hv : Validated n accept) : n.base ∈ n.headers := by
  have ⟨htip, A, path, _, hl, _⟩ := hv
  exact lineage_sub n n.tip htip n.base (by rw [hl]; simp)

theorem getPathFromBase_congr {r : HeaderAnchored} {n n' : NodeForkChoice β σ} (ht : Tree r n) (ht' : Tree r n')
    {x : HeaderAnchored} (hx : x ∈ n.headers) (hx' : x ∈ n'.headers) (hl : n'.lineage x = n.lineage x)
    (hb : n'.base = n.base) : n'.getPathFromBase x = n.getPathFromBase x := by
  unfold getPathFromBase
  rw [getAncestors_eq ht hx, getAncestors_eq ht' hx', hl, hb]

theorem Shrinks.validated {r : HeaderAnchored} {n n' : NodeForkChoice β σ} {accept : σ → HeaderAnchored → β → Except String σ}
    (ht : Tree r n) (hs : Shrinks n n') (hv : Validated n accept) (htip : n'.tip = n.tip) (hb : n'.base = n.base)
    (hsb : n'.stateBase = n.stateBase) (hm : n'.tip ∈ n'.headers) : Validated n' accept := by
  have ⟨_, A, path, s, hl, ha⟩ := hv
  have hl' : n'.lineage n'.tip = A ++ n'.base :: path := by rw [hs.lineage ht _ hm, htip, hl, hb]
  refine ⟨hm, A, path, s, hl', ?_⟩
  rw [hsb]
  refine Accepts.congr (fun x hx => hs.blocks x ?_) ha
  exact lineage_sub n' n'.tip hm x (by rw [hl']; simp [hx])

theorem lineage_headers {n n' : NodeForkChoice β σ} (hh : n'.headers = n.headers) : ∀ x, n'.lineage x = n.lineage x := by
  have hf : ∀ x, n'.findPrevious x = n.findPrevious x := fun x => by
    unfold findPrevious findHeader
    rw [hh]
  apply lineage_induct n
  · intro x h
    rcases lineage_cases n' x with h' | ⟨p, hp, hlt, h'⟩
    · rw [h', h]
    · rw [hf] at hp
      rw [lineage_some hp hlt] at h
      have h2 : n.lineage p ++ [x] = [] ++ [x] := h
      have h3 := (List.append_inj' h2 rfl).1
      have := mem_lineage_self n p
      rw [h3] at this
      simp at this
  · intro x p hp hlt h ih
    rw [lineage_some ((hf x).trans hp) hlt, h, ih]

theorem Tree.of_headers {r : HeaderAnchored} {n n' : NodeForkChoice β σ} (ht : Tree r n) (hh : n'.headers = n.headers) :
    Tree r n' where
  unique := by rw [hh]; exact ht.unique
  rootOnly := fun h hm he => ht.rootOnly h (hh ▸ hm) he
  linked := fun h hm z hz => by rw [hh]; exact ht.linked h (hh ▸ hm) z hz
  aboveRoot := fun h hm => ht.aboveRoot h (hh ▸ hm)

def Longest (n : NodeForkChoice β σ) (installAt : HeaderAnchored → σ) : Prop :=
  ∀ h ∈ n.headers, h.height > n.tip.height →
    ((n.getPathFromFork h).all fun (step : HeaderAnchored) => (n.findBlock step).isSome) = true →
    ∀ path, (n.reinstallWhenForkBelowBase installAt h).getPathFromBase h = some path →
      ∃ step ∈ path, n.findBlock step = none

theorem reinstall_headers (n : NodeForkChoice β σ) (installAt : HeaderAnchored → σ) (x : HeaderAnchored) :
    (n.reinstallWhenForkBelowBase installAt x).headers = n.headers ∧ (n.reinstallWhenForkBelowBase installAt x).blocks = n.blocks := by
  unfold reinstallWhenForkBelowBase
  split
  · exact ⟨rfl, rfl⟩
  · split <;> exact ⟨rfl, rfl⟩

theorem reinstall_cases {r : HeaderAnchored} {c : NodeForkChoice β σ} (installAt : HeaderAnchored → σ) (ht : Tree r c)
    {T : HeaderAnchored} (hT : T ∈ c.headers) :
    (c.getPathFromBase T ≠ none ∧ c.reinstallWhenForkBelowBase installAt T = c) ∨
    (c.getPathFromBase T = none ∧ ∃ B, B ∈ c.lineage T ∧ B ∈ c.getAncestors T ∧
      B.height = T.height - BITCOIN_REORG_MARGIN ∧
      c.reinstallWhenForkBelowBase installAt T = { c with base := B, stateBase := installAt B, tip := B }) ∨
    (c.getPathFromBase T = none ∧ c.reinstallWhenForkBelowBase installAt T = c) := by
  have heq : c.reinstallWhenForkBelowBase installAt T =
      match c.getPathFromBase T with
      | some _ => c
      | none =>
        match (c.getAncestors T).find? fun (ancestor : HeaderAnchored) => ancestor.height == T.height - BITCOIN_REORG_MARGIN with
        | some baseNew => { c with base := baseNew, stateBase := installAt baseNew, tip := baseNew }
        | none => c := rfl
  rw [heq]
  cases hp : c.getPathFromBase T with
  | some path => exact Or.inl ⟨by simp, rfl⟩
  | none =>
    right
    cases hf : (c.getAncestors T).find? fun (ancestor : HeaderAnchored) => ancestor.height == T.height - BITCOIN_REORG_MARGIN with
    | none => exact Or.inr ⟨rfl, rfl⟩
    | some B =>
      left
      have hmem := List.mem_of_find?_eq_some hf
      have hh := List.find?_some hf
      simp only [beq_iff_eq] at hh
      refine ⟨rfl, B, ?_, hmem, hh, rfl⟩
      rw [getAncestors_eq ht hT] at hmem
      exact hmem

theorem getPathFromBase_sub {r : HeaderAnchored} {n : NodeForkChoice β σ} (ht : Tree r n) {x : HeaderAnchored}
    (hx : x ∈ n.headers) {path : List HeaderAnchored} (hp : n.getPathFromBase x = some path) :
    ∀ s ∈ path, s ∈ n.lineage x := by
  unfold getPathFromBase at hp
  rw [getAncestors_eq ht hx] at hp
  split at hp
  · rename_i y path' heq
    simp at hp
    subst hp
    have ⟨A, hA, _⟩ := dropWhile_eq_cons _ _ y _ heq
    intro s hs
    rw [hA]
    simp [hs]
  · simp at hp

theorem getPathFromFork_sub {r : HeaderAnchored} {n : NodeForkChoice β σ} (ht : Tree r n) {x : HeaderAnchored}
    (hx : x ∈ n.headers) : ∀ s ∈ n.getPathFromFork x, s ∈ n.lineage x := by
  intro s hs
  unfold getPathFromFork at hs
  rw [getAncestors_eq ht hx] at hs
  exact (List.dropWhile_sublist _).subset hs

theorem isAncestorOfTip_congr {r : HeaderAnchored} {n n' : NodeForkChoice β σ} (ht : Tree r n) (hs : Shrinks n n')
    (htip : n'.tip = n.tip) (hm : n'.tip ∈ n'.headers) : n'.isAncestorOfTip = n.isAncestorOfTip := by
  funext h
  unfold isAncestorOfTip
  have hmn : n.tip ∈ n.headers := by rw [← htip]; exact hs.sub.subset hm
  rw [getAncestors_eq (hs.tree ht) hm, hs.lineage ht _ hm, htip, getAncestors_eq ht hmn]

theorem getPathFromFork_congr {r : HeaderAnchored} {n n' : NodeForkChoice β σ} (ht : Tree r n) (hs : Shrinks n n')
    (htip : n'.tip = n.tip) (hm : n'.tip ∈ n'.headers) {x : HeaderAnchored} (hx : x ∈ n'.headers) :
    n'.getPathFromFork x = n.getPathFromFork x := by
  unfold getPathFromFork
  rw [isAncestorOfTip_congr ht hs htip hm, getAncestors_eq (hs.tree ht) hx, getAncestors_eq ht (hs.sub.subset hx),
    hs.lineage ht x hx]

theorem reinstall_congr {r : HeaderAnchored} {n n' : NodeForkChoice β σ} (ht : Tree r n) (hs : Shrinks n n')
    (hb : n'.base = n.base) (installAt : HeaderAnchored → σ) {x : HeaderAnchored} (hx : x ∈ n'.headers) :
    (n'.reinstallWhenForkBelowBase installAt x).getPathFromBase x =
      (n.reinstallWhenForkBelowBase installAt x).getPathFromBase x := by
  have ht' := hs.tree ht
  have hxn := hs.sub.subset hx
  have hpb : n'.getPathFromBase x = n.getPathFromBase x := getPathFromBase_congr ht ht' hxn hx (hs.lineage ht x hx) hb
  unfold reinstallWhenForkBelowBase
  rw [hpb]
  cases hq : n.getPathFromBase x with
  | some _ =>
    simp only
    rw [hpb, hq]
  | none =>
    simp only
    rw [getAncestors_eq ht' hx, getAncestors_eq ht hxn, hs.lineage ht x hx]
    cases hf : (n.lineage x).find? fun (ancestor : HeaderAnchored) => ancestor.height == x.height - BITCOIN_REORG_MARGIN with
    | none =>
      simp only
      rw [hpb, hq]
    | some B =>
      simp only
      refine getPathFromBase_congr (n := { n with base := B, stateBase := installAt B, tip := B })
        (n' := { n' with base := B, stateBase := installAt B, tip := B }) (ht.of_headers rfl) (ht'.of_headers rfl) hxn hx ?_ rfl
      rw [lineage_headers (n := n') (n' := { n' with base := B, stateBase := installAt B, tip := B }) rfl,
        lineage_headers (n := n) (n' := { n with base := B, stateBase := installAt B, tip := B }) rfl, hs.lineage ht x hx]

theorem Shrinks.longest {r : HeaderAnchored} {n n' : NodeForkChoice β σ} (ht : Tree r n) (hs : Shrinks n n')
    (installAt : HeaderAnchored → σ) (hlong : Longest n installAt) (htip : n'.tip = n.tip) (hb : n'.base = n.base)
    (hm : n'.tip ∈ n'.headers) : Longest n' installAt := by
  have ht' := hs.tree ht
  intro h hh hgt hfork path hp
  have hhn := hs.sub.subset hh
  have hforkEq := getPathFromFork_congr ht hs htip hm hh
  rw [reinstall_congr ht hs hb installAt hh] at hp
  have hfork' : ((n.getPathFromFork h).all fun (step : HeaderAnchored) => (n.findBlock step).isSome) = true := by
    rw [List.all_eq_true] at hfork ⊢
    intro s hsm
    rw [← hforkEq] at hsm
    have hsh : s ∈ n'.headers := lineage_sub n' h hh s (getPathFromFork_sub ht' hh s hsm)
    rw [← hs.blocks s hsh]
    exact hfork s hsm
  have ⟨step, hstep, hnone⟩ := hlong h hhn (htip ▸ hgt) hfork' path hp
  refine ⟨step, hstep, ?_⟩
  have hR := reinstall_headers n installAt h
  have htR : Tree r (n.reinstallWhenForkBelowBase installAt h) := ht.of_headers hR.1
  have hsl := getPathFromBase_sub htR (by rw [hR.1]; exact hhn) hp step hstep
  rw [lineage_headers hR.1, ← hs.lineage ht h hh] at hsl
  rw [hs.blocks step (lineage_sub n' h hh step hsl), hnone]

theorem shrinks_of_eq {n n' : NodeForkChoice β σ} (hh : n'.headers = n.headers) (hb : n'.blocks = n.blocks) :
    Shrinks n n' := by
  refine ⟨by rw [hh]; exact List.Sublist.refl _, fun _ _ p hp _ => by rw [hh]; exact hp, fun x _ => ?_⟩
  unfold findBlock
  rw [hb]

theorem cutOff_keeps {r : HeaderAnchored} {n : NodeForkChoice β σ} (ht : Tree r n) (H : HeaderAnchored)
    {x : HeaderAnchored} (hx : x ∈ n.headers) (hne : ∀ a ∈ n.lineage x, a.hash ≠ H.hash) :
    x ∈ (n.cutOff H).headers := by
  refine (cutOff_spec ht H).2.1 x hx fun hd => ?_
  have ⟨y, hy, hyh⟩ := desc_lineage ht hd hx
  exact hne y hy hyh

theorem foldl_cutOff {r : HeaderAnchored} {n : NodeForkChoice β σ} (ht : Tree r n) (htip : n.tip ∈ n.headers) :
    ∀ (roots : List HeaderAnchored) (c : NodeForkChoice β σ), Shrinks n c → c.tip = n.tip → c.base = n.base →
      c.stateBase = n.stateBase → c.tip ∈ c.headers → (∀ R ∈ roots, ∀ a ∈ n.lineage n.tip, a.hash ≠ R.hash) →
      Shrinks n (roots.foldl cutOff c) ∧ (roots.foldl cutOff c).tip = n.tip ∧ (roots.foldl cutOff c).base = n.base ∧
        (roots.foldl cutOff c).stateBase = n.stateBase ∧ (roots.foldl cutOff c).tip ∈ (roots.foldl cutOff c).headers
  | [], c, hs, h1, h2, h3, h4, _ => ⟨hs, h1, h2, h3, h4⟩
  | R :: roots, c, hs, h1, h2, h3, h4, hr => by
    have htc := hs.tree ht
    have hkeep : c.tip ∈ (c.cutOff R).headers := by
      refine cutOff_keeps htc R h4 fun a ha => ?_
      rw [hs.lineage ht _ h4, h1] at ha
      exact hr R (by simp) a ha
    exact foldl_cutOff ht htip roots (c.cutOff R) (hs.trans (shrinks_cutOff htc R)) h1 h2 h3 hkeep
      fun R' hR' => hr R' (by simp [hR'])

theorem dropForksDeep_spec {r : HeaderAnchored} {n : NodeForkChoice β σ} {accept : σ → HeaderAnchored → β → Except String σ}
    (ht : Tree r n) (hv : Validated n accept) :
    Shrinks n n.dropForksDeep ∧ n.dropForksDeep.tip = n.tip ∧ n.dropForksDeep.base = n.base ∧
      n.dropForksDeep.stateBase = n.stateBase ∧ Tree r n.dropForksDeep ∧ Validated n.dropForksDeep accept ∧
      (∀ installAt : HeaderAnchored → σ, Longest n installAt → Longest n.dropForksDeep installAt) := by
  have htip := hv.1
  have ⟨hs, h1, h2, h3, h4⟩ := foldl_cutOff ht htip
    (n.headers.filter fun (header : HeaderAnchored) =>
      !n.isAncestorOfTip header &&
        match n.findPrevious header with
        | some previous => n.isAncestorOfTip previous && previous.height < n.getHeightBlockStoredOldest
        | none => false)
    n (Shrinks.refl n) rfl rfl rfl htip (by
      intro R hR a ha he
      simp only [List.mem_filter, Bool.and_eq_true, Bool.not_eq_true'] at hR
      have := (isAncestorOfTip_iff ht htip R).mpr ⟨a, ha, he⟩
      rw [hR.2.1] at this
      exact Bool.false_ne_true this)
  have hd : n.dropForksDeep = (n.headers.filter fun (header : HeaderAnchored) =>
      !n.isAncestorOfTip header &&
        match n.findPrevious header with
        | some previous => n.isAncestorOfTip previous && previous.height < n.getHeightBlockStoredOldest
        | none => false).foldl cutOff n := rfl
  rw [hd]
  refine ⟨hs, h1, h2, h3, hs.tree ht, hs.validated ht hv h1 h2 h3 h4, fun installAt hl => hs.longest ht installAt hl h1 h2 h4⟩


theorem validate_walk {n : NodeForkChoice β σ} {accept : σ → HeaderAnchored → β → Except String σ} :
    ∀ (path : List HeaderAnchored) (reached : HeaderAnchored) (state : σ), (∀ x ∈ path, (n.findBlock x).isSome) →
      ∃ pre post stateEnd, path = pre ++ post ∧ Accepts n accept state pre stateEnd ∧
        validatePath.walk n accept reached state path = ((reached :: pre).getLast (List.cons_ne_nil _ _), stateEnd, post.head?)
  | [], reached, state, _ => ⟨[], [], state, rfl, rfl, rfl⟩
  | x :: path, reached, state, hb => by
    have hx := hb x (by simp)
    cases hf : n.findBlock x with
    | none => rw [hf] at hx; simp at hx
    | some block =>
      cases ha : accept state x block with
      | error e =>
        refine ⟨[], x :: path, state, rfl, rfl, ?_⟩
        simp [validatePath.walk, hf, ha]
      | ok stateNext =>
        have ⟨pre, post, stateEnd, hp, hacc, hw⟩ := validate_walk (n := n) (accept := accept) path x stateNext (fun y hy => hb y (by simp [hy]))
        refine ⟨x :: pre, post, stateEnd, by rw [hp]; rfl, ⟨block, stateNext, hf, ha, hacc⟩, ?_⟩
        simp only [validatePath.walk, hf, ha]
        rw [hw]
        simp

def tallestStep (isPreferred : HeaderAnchored → Bool) (tallest : Option HeaderAnchored) (header : HeaderAnchored) :
    Option HeaderAnchored :=
  match tallest with
  | none => some header
  | some current =>
    if header.height > current.height || header.height == current.height && isPreferred header && !isPreferred current then
      some header
    else
      tallest

theorem findTallest_eq (headers : List HeaderAnchored) (isPreferred : HeaderAnchored → Bool) :
    findTallest headers isPreferred = headers.foldl (tallestStep isPreferred) none := rfl

theorem tallest_fold (isPreferred : HeaderAnchored → Bool) : ∀ (l : List HeaderAnchored) (c : HeaderAnchored),
    ∃ t, l.foldl (tallestStep isPreferred) (some c) = some t ∧ (t = c ∨ t ∈ l) ∧ c.height ≤ t.height ∧
      ∀ x ∈ l, x.height ≤ t.height
  | [], c => ⟨c, rfl, Or.inl rfl, Nat.le_refl _, by simp⟩
  | x :: l, c => by
    simp only [List.foldl_cons, tallestStep]
    split
    · rename_i hc
      have ⟨t, ht, hm, hct, hl⟩ := tallest_fold isPreferred l x
      refine ⟨t, ht, ?_, ?_, ?_⟩
      · rcases hm with h | h
        · exact Or.inr (h ▸ List.mem_cons_self)
        · exact Or.inr (List.mem_cons_of_mem _ h)
      · simp only [Bool.or_eq_true, decide_eq_true_eq, Bool.and_eq_true, beq_iff_eq] at hc
        omega
      · intro y hy
        rcases List.mem_cons.mp hy with rfl | hy
        · exact hct
        · exact hl y hy
    · rename_i hc
      have ⟨t, ht, hm, hct, hl⟩ := tallest_fold isPreferred l c
      refine ⟨t, ht, ?_, hct, ?_⟩
      · rcases hm with h | h
        · exact Or.inl h
        · exact Or.inr (List.mem_cons_of_mem _ h)
      · intro y hy
        rcases List.mem_cons.mp hy with rfl | hy
        · simp only [Bool.or_eq_true, decide_eq_true_eq, Bool.and_eq_true, beq_iff_eq, not_or] at hc
          omega
        · exact hl y hy

theorem findTallest_some {headers : List HeaderAnchored} {isPreferred : HeaderAnchored → Bool} {t : HeaderAnchored}
    (h : findTallest headers isPreferred = some t) : t ∈ headers ∧ ∀ x ∈ headers, x.height ≤ t.height := by
  rw [findTallest_eq] at h
  cases headers with
  | nil => simp at h
  | cons x l =>
    simp only [List.foldl_cons, tallestStep] at h
    have ⟨t', ht', hm, hxt, hl⟩ := tallest_fold isPreferred l x
    rw [ht'] at h
    cases h
    refine ⟨?_, ?_⟩
    · rcases hm with h | h
      · exact h ▸ List.mem_cons_self
      · exact List.mem_cons_of_mem _ h
    · intro y hy
      rcases List.mem_cons.mp hy with rfl | hy
      · exact hxt
      · exact hl y hy

theorem findTallest_none {headers : List HeaderAnchored} {isPreferred : HeaderAnchored → Bool}
    (h : findTallest headers isPreferred = none) : headers = [] := by
  rw [findTallest_eq] at h
  cases headers with
  | nil => rfl
  | cons x l =>
    simp only [List.foldl_cons, tallestStep] at h
    have ⟨t', ht', _⟩ := tallest_fold isPreferred l x
    rw [ht'] at h
    cases h

def candidate (c : NodeForkChoice β σ) (installAt : HeaderAnchored → σ) (header : HeaderAnchored) :
    Option (HeaderAnchored × List HeaderAnchored) :=
  if header.height > c.tip.height then
    if (c.getPathFromFork header).all fun (step : HeaderAnchored) => (c.findBlock step).isSome then
      match (c.reinstallWhenForkBelowBase installAt header).getPathFromBase header with
      | some path => if path.all fun (step : HeaderAnchored) => (c.findBlock step).isSome then some (header, path) else none
      | none => none
    else
      none
  else
    none

theorem loop_succ (accept : σ → HeaderAnchored → β → Except String σ) (installAt : HeaderAnchored → σ) (fuel : Nat)
    (c : NodeForkChoice β σ) :
    updateTip.loop accept installAt (fuel + 1) c =
      match findTallest ((c.headers.filterMap (c.candidate installAt)).map Prod.fst) (fun _ => false) with
      | none => c.dropForksDeep
      | some tallest =>
        match (c.headers.filterMap (c.candidate installAt)).find?
            fun (cand : HeaderAnchored × List HeaderAnchored) => bytesEqual cand.1.hash tallest.hash with
        | none => c.dropForksDeep
        | some (_, path) =>
          match (c.reinstallWhenForkBelowBase installAt tallest).validatePath accept path with
          | (reached, _, rejected) =>
            updateTip.loop accept installAt fuel (match rejected with
              | some header => ({ c.reinstallWhenForkBelowBase installAt tallest with tip := reached } : NodeForkChoice β σ).cutOff header
              | none => { c.reinstallWhenForkBelowBase installAt tallest with tip := reached }) := rfl

theorem loop_zero (accept : σ → HeaderAnchored → β → Except String σ) (installAt : HeaderAnchored → σ)
    (c : NodeForkChoice β σ) : updateTip.loop accept installAt 0 c = c.dropForksDeep := rfl

theorem mem_candidates {c : NodeForkChoice β σ} {installAt : HeaderAnchored → σ} {t : HeaderAnchored}
    {path : List HeaderAnchored} (h : (t, path) ∈ c.headers.filterMap (c.candidate installAt)) :
    t ∈ c.headers ∧ t.height > c.tip.height ∧
      ((c.getPathFromFork t).all fun (step : HeaderAnchored) => (c.findBlock step).isSome) = true ∧
      (c.reinstallWhenForkBelowBase installAt t).getPathFromBase t = some path ∧ ∀ s ∈ path, (c.findBlock s).isSome := by
  have ⟨a, ha, hc⟩ := List.mem_filterMap.mp h
  unfold candidate at hc
  by_cases hgt : a.height > c.tip.height
  · simp only [hgt, ↓reduceIte] at hc
    by_cases hf : ((c.getPathFromFork a).all fun (step : HeaderAnchored) => (c.findBlock step).isSome) = true
    · simp only [hf, ↓reduceIte] at hc
      cases hp : (c.reinstallWhenForkBelowBase installAt a).getPathFromBase a with
      | none => simp only [hp] at hc; cases hc
      | some p =>
        simp only [hp] at hc
        by_cases hall : (p.all fun (step : HeaderAnchored) => (c.findBlock step).isSome) = true
        · simp only [hall, ↓reduceIte, Option.some.injEq, Prod.mk.injEq] at hc
          obtain ⟨rfl, rfl⟩ := hc
          exact ⟨ha, hgt, hf, hp, fun s hs => List.all_eq_true.mp hall s hs⟩
        · simp only [hall] at hc
          cases hc
    · simp only [hf] at hc
      cases hc
  · simp only [hgt, ↓reduceIte] at hc
    cases hc

theorem candidates_nil_iff {c : NodeForkChoice β σ} {installAt : HeaderAnchored → σ} :
    c.headers.filterMap (c.candidate installAt) = [] ↔ Longest c installAt := by
  rw [List.filterMap_eq_nil_iff]
  constructor
  · intro h x hx hgt hf path hp
    have hc := h x hx
    unfold candidate at hc
    simp only [hgt, ↓reduceIte, hf, hp] at hc
    refine Classical.byContradiction fun hno => ?_
    have hall : (path.all fun (step : HeaderAnchored) => (c.findBlock step).isSome) = true := by
      refine List.all_eq_true.mpr fun s hs => ?_
      cases hfb : c.findBlock s with
      | none => exact absurd ⟨s, hs, hfb⟩ hno
      | some _ => rfl
    simp only [hall, ↓reduceIte] at hc
    cases hc
  · intro h x hx
    unfold candidate
    by_cases hgt : x.height > c.tip.height
    · simp only [hgt, ↓reduceIte]
      by_cases hf : ((c.getPathFromFork x).all fun (step : HeaderAnchored) => (c.findBlock step).isSome) = true
      · simp only [hf, ↓reduceIte]
        cases hp : (c.reinstallWhenForkBelowBase installAt x).getPathFromBase x with
        | none => rfl
        | some path =>
          have ⟨s, hs, hn⟩ := h x hx hgt hf path hp
          have : (path.all fun (step : HeaderAnchored) => (c.findBlock step).isSome) = false := by
            simp only [List.all_eq_false]
            exact ⟨s, hs, by simp [hn]⟩
          simp only [this]
          rfl
      · simp only [hf]
        rfl
    · simp only [hgt, ↓reduceIte]

theorem lineage_getLast (n : NodeForkChoice β σ) {x y : HeaderAnchored} {A B C : List HeaderAnchored}
    (hl : n.lineage x = A ++ y :: (B ++ C)) :
    n.lineage ((y :: B).getLast (List.cons_ne_nil _ _)) = A ++ y :: B := by
  have e := List.dropLast_concat_getLast (List.cons_ne_nil y B)
  have hl' : n.lineage x = (A ++ (y :: B).dropLast) ++ (y :: B).getLast (List.cons_ne_nil _ _) :: C := by
    rw [hl]
    calc A ++ y :: (B ++ C) = A ++ ((y :: B) ++ C) := rfl
      _ = A ++ (((y :: B).dropLast ++ [(y :: B).getLast (List.cons_ne_nil _ _)]) ++ C) := by rw [e]
      _ = _ := by simp
  rw [lineage_prefix n x _ _ _ hl', List.append_assoc, e]

theorem eq_of_lineage_eq (n : NodeForkChoice β σ) {x y : HeaderAnchored} (h : n.lineage x = n.lineage y) : x = y := by
  have ⟨A1, h1⟩ := lineage_last n x
  have ⟨A2, h2⟩ := lineage_last n y
  rw [h1, h2] at h
  have := (List.append_inj' h rfl).2
  simpa using this

theorem length_lt_of_sublist {α : Type} {l l' : List α} {a : α} (hs : l'.Sublist l) (ha : a ∈ l) (hn : a ∉ l') :
    l'.length < l.length := by
  rcases Nat.lt_or_ge l'.length l.length with h | h
  · exact h
  · have := hs.eq_of_length (Nat.le_antisymm hs.length_le h)
    rw [this] at hn
    exact absurd ha hn

def IndexOf (stack : List (ByteArray × List TXOutputTokenAnchor)) (hash : ByteArray) (i : Nat) : Prop :=
  (stack.map Prod.fst)[i]? = some hash

theorem IndexOf.lt {stack : List (ByteArray × List TXOutputTokenAnchor)} {hash : ByteArray} {i : Nat}
    (h : IndexOf stack hash i) : i < stack.length := by
  have ⟨hi, _⟩ := List.getElem?_eq_some_iff.mp h
  simpa using hi

theorem IndexOf.unique {stack : List (ByteArray × List TXOutputTokenAnchor)} {hash : ByteArray} {i j : Nat}
    (hd : (stack.map Prod.fst).Nodup) (hi : IndexOf stack hash i) (hj : IndexOf stack hash j) : i = j :=
  (hd.getElem?_inj (by simpa using hi.lt)).mp (hi.trans hj.symm)

theorem indexOf_of_mem {stack : List (ByteArray × List TXOutputTokenAnchor)} {entry : ByteArray × List TXOutputTokenAnchor}
    (he : entry ∈ stack) : ∃ i, IndexOf stack entry.1 i := by
  obtain ⟨i, hi⟩ := List.mem_iff_getElem?.mp he
  exact ⟨i, by simp [IndexOf, hi]⟩

theorem IndexOf.append {stack more : List (ByteArray × List TXOutputTokenAnchor)} {hash : ByteArray} {i : Nat}
    (h : IndexOf stack hash i) : IndexOf (stack ++ more) hash i := by
  have hl := h.lt
  unfold IndexOf at *
  rw [List.map_append, List.getElem?_append_left (by simpa using hl)]
  exact h

theorem IndexOf.of_append {stack : List (ByteArray × List TXOutputTokenAnchor)} {top : ByteArray × List TXOutputTokenAnchor}
    {hash : ByteArray} {i : Nat} (h : IndexOf (stack ++ [top]) hash i) (hne : hash ≠ top.1) : IndexOf stack hash i := by
  unfold IndexOf at *
  rw [List.map_append] at h
  rcases Nat.lt_or_ge i stack.length with hi | hi
  · rw [List.getElem?_append_left (by simpa using hi)] at h
    exact h
  · rw [List.getElem?_append_right (by simpa using hi)] at h
    simp only [List.length_map, List.map_cons, List.map_nil] at h
    rcases Nat.lt_or_ge (i - stack.length) 1 with h1 | h1
    · have : i - stack.length = 0 := by omega
      rw [this] at h
      simp at h
      exact absurd h.symm hne
    · rw [List.getElem?_eq_none (by simpa using h1)] at h
      cases h

theorem indexOf_top (stack : List (ByteArray × List TXOutputTokenAnchor)) (top : ByteArray × List TXOutputTokenAnchor) :
    IndexOf (stack ++ [top]) top.1 stack.length := by
  simp [IndexOf]

structure Anchoring (headerRoot : HeaderAnchored) (sha256 : ByteArray → ByteArray) (iDToken : ByteArray)
    (stack : List (ByteArray × List TXOutputTokenAnchor)) (lengthMax : Nat) (n : NodeForkChoice β σ) : Prop where
  distinct : (stack.map Prod.fst).Nodup
  rootOff : ∀ entry ∈ stack, entry.1 ≠ headerRoot.hashBlockBitcoin
  anchored : ∀ h ∈ n.headers, h ≠ headerRoot → ∃ entry ∈ stack, entry.1 = h.hashBlockBitcoin ∧
    ∃ anchor ∈ drawAnchorsWinner sha256 entry.1 entry.2, anchor.iDToken = iDToken ∧ anchor.hashBlockReferenced = h.hash
  ordered : ∀ h ∈ n.headers, ∀ p ∈ n.headers, h.hashPrevious = some p.hash → p ≠ headerRoot →
    ∃ i j, IndexOf stack h.hashBlockBitcoin i ∧ IndexOf stack p.hashBlockBitcoin j ∧ j < i
  deep : n.base = headerRoot ∨ ∃ i, IndexOf stack n.base.hashBlockBitcoin i ∧ i + 7 ≤ lengthMax
  lengthLe : stack.length ≤ lengthMax

theorem Anchoring.index {r : HeaderAnchored} {sha256 : ByteArray → ByteArray} {iDToken : ByteArray}
    {stack : List (ByteArray × List TXOutputTokenAnchor)} {m : Nat} {n : NodeForkChoice β σ}
    (ha : Anchoring r sha256 iDToken stack m n) {h : HeaderAnchored} (hh : h ∈ n.headers) (hr : h ≠ r) :
    ∃ i, IndexOf stack h.hashBlockBitcoin i := by
  have ⟨entry, he, heq, _⟩ := ha.anchored h hh hr
  have ⟨i, hi⟩ := indexOf_of_mem he
  exact ⟨i, heq ▸ hi⟩

theorem Anchoring.shrink {r : HeaderAnchored} {sha256 : ByteArray → ByteArray} {iDToken : ByteArray}
    {stack : List (ByteArray × List TXOutputTokenAnchor)} {m : Nat} {n n' : NodeForkChoice β σ}
    (ha : Anchoring r sha256 iDToken stack m n) (hs : n'.headers ⊆ n.headers) (hb : n'.base = n.base) :
    Anchoring r sha256 iDToken stack m n' where
  distinct := ha.distinct
  rootOff := ha.rootOff
  anchored := fun h hh hr => ha.anchored h (hs hh) hr
  ordered := fun h hh p hp he hr => ha.ordered h (hs hh) p (hs hp) he hr
  deep := hb ▸ ha.deep
  lengthLe := ha.lengthLe

theorem lineage_root {r : HeaderAnchored} {n : NodeForkChoice β σ} (hRoot : r.hashPrevious = none) :
    n.lineage r = [r] := by
  apply lineage_none
  simp [findPrevious, hRoot]

theorem lineage_index {r : HeaderAnchored} {sha256 : ByteArray → ByteArray} {iDToken : ByteArray}
    {stack : List (ByteArray × List TXOutputTokenAnchor)} {m : Nat} {n : NodeForkChoice β σ}
    (hRoot : r.hashPrevious = none) (ht : Tree r n) (ha : Anchoring r sha256 iDToken stack m n) :
    ∀ x, x ∈ n.headers → ∀ y ∈ n.lineage x, y ≠ r →
      ∃ i j, IndexOf stack x.hashBlockBitcoin i ∧ IndexOf stack y.hashBlockBitcoin j ∧ j + (x.height - y.height) ≤ i := by
  apply lineage_induct n
  · intro x h hx y hy hr
    rw [h] at hy
    simp at hy
    subst hy
    have ⟨i, hi⟩ := ha.index hx hr
    exact ⟨i, i, hi, hi, by omega⟩
  · intro x p hp hlt h ih hx y hy hr
    rw [h] at hy
    rcases List.mem_append.mp hy with hy | hy
    · have ⟨hpm, he⟩ := findPrevious_some hp
      have hpr : p ≠ r := by
        intro hpr
        subst hpr
        rw [lineage_root hRoot] at hy
        simp at hy
        exact hr hy
      have ⟨i', j', hi', hj', hle⟩ := ih hpm y hy hr
      have ⟨i0, j0, hi0, hj0, hlt0⟩ := ha.ordered x hx p hpm he hpr
      have := hj0.unique ha.distinct hi'
      have hh := ht.previous hx hp
      have := (lineage_height n p y hy).1
      exact ⟨i0, j', hi0, hj', by omega⟩
    · simp at hy
      subst hy
      have ⟨i, hi⟩ := ha.index hx hr
      exact ⟨i, i, hi, hi, by omega⟩

theorem Accepts.mono {n n' : NodeForkChoice β σ} {accept : σ → HeaderAnchored → β → Except String σ}
    (hb : ∀ x block, n.findBlock x = some block → n'.findBlock x = some block) :
    ∀ {state stateEnd : σ} {path : List HeaderAnchored},
      Accepts n accept state path stateEnd → Accepts n' accept state path stateEnd
  | _, _, [], h => h
  | _, _, _ :: _, ⟨block, stateNext, hf, ha, hr⟩ => ⟨block, stateNext, hb _ _ hf, ha, Accepts.mono hb hr⟩

theorem lineage_heights {r : HeaderAnchored} {n : NodeForkChoice β σ} (ht : Tree r n) :
    ∀ x, x ∈ n.headers → ∀ k, r.height ≤ k → k ≤ x.height → ∃ y ∈ n.lineage x, y.height = k := by
  apply lineage_induct n
  · intro x h hx k hk1 hk2
    rcases Nat.lt_or_ge k x.height with hk | hk
    · have hr : x ≠ r := by
        intro he
        subst he
        omega
      have ⟨p, _, hp, hh, hl⟩ := ht.parent hx hr
      rw [h] at hl
      have h2 : [] ++ [x] = n.lineage p ++ [x] := hl
      have h3 := (List.append_inj' h2 rfl).1
      have := mem_lineage_self n p
      rw [← h3] at this
      simp at this
    · exact ⟨x, mem_lineage_self n x, by omega⟩
  · intro x p hp hlt h ih hx k hk1 hk2
    rcases Nat.lt_or_ge k x.height with hk | hk
    · have hh := ht.previous hx hp
      have ⟨y, hy, hyk⟩ := ih (findPrevious_some hp).1 k hk1 (by omega)
      exact ⟨y, by rw [h]; simp [hy], hyk⟩
    · exact ⟨x, mem_lineage_self n x, by omega⟩

def winnerStep (sha256 : ByteArray → ByteArray) (hashBlockBitcoin : ByteArray)
    (winners : List (ByteArray × TXOutputTokenAnchor)) (anchor : TXOutputTokenAnchor) : List (ByteArray × TXOutputTokenAnchor) :=
  let score := sha256 (hashBlockBitcoin ++ anchor.hashBlockReferenced ++ anchor.hashBlockPreviousReferenced)
  let isSameToken := fun (winner : ByteArray × TXOutputTokenAnchor) => bytesEqual winner.2.iDToken anchor.iDToken
  match winners.find? isSameToken with
  | none => winners ++ [(score, anchor)]
  | some (scoreWinner, _) =>
    if isLessThan score scoreWinner then
      winners.map fun (winner : ByteArray × TXOutputTokenAnchor) => if isSameToken winner then (score, anchor) else winner
    else
      winners

theorem drawAnchorsWinner_eq (sha256 : ByteArray → ByteArray) (hashBlockBitcoin : ByteArray) (anchors : List TXOutputTokenAnchor) :
    drawAnchorsWinner sha256 hashBlockBitcoin anchors = (anchors.foldl (winnerStep sha256 hashBlockBitcoin) []).map Prod.snd :=
  rfl

theorem winnerStep_nodup (sha256 : ByteArray → ByteArray) (hashBlockBitcoin : ByteArray)
    (winners : List (ByteArray × TXOutputTokenAnchor)) (anchor : TXOutputTokenAnchor)
    (h : (winners.map fun (winner : ByteArray × TXOutputTokenAnchor) => winner.2.iDToken).Nodup) :
    ((winnerStep sha256 hashBlockBitcoin winners anchor).map fun (winner : ByteArray × TXOutputTokenAnchor) => winner.2.iDToken).Nodup := by
  unfold winnerStep
  dsimp only
  split
  · next hf =>
    rw [List.find?_eq_none] at hf
    rw [List.map_append, List.nodup_append]
    refine ⟨h, by simp, ?_⟩
    intro a ha b hb
    simp only [List.map_cons, List.map_nil, List.mem_singleton] at hb
    subst hb
    simp only [List.mem_map] at ha
    obtain ⟨w, hw, rfl⟩ := ha
    intro he
    exact hf w hw (by simp [bytesEqual_eq, he])
  · split
    · rw [List.map_map]
      have : ((fun (winner : ByteArray × TXOutputTokenAnchor) => winner.2.iDToken) ∘
          fun (winner : ByteArray × TXOutputTokenAnchor) =>
            if bytesEqual winner.2.iDToken anchor.iDToken then
              (sha256 (hashBlockBitcoin ++ anchor.hashBlockReferenced ++ anchor.hashBlockPreviousReferenced), anchor)
            else winner) = fun (winner : ByteArray × TXOutputTokenAnchor) => winner.2.iDToken := by
        funext w
        simp only [Function.comp]
        by_cases hw : bytesEqual w.2.iDToken anchor.iDToken
        · simp only [hw, ↓reduceIte]
          simp [bytesEqual_eq] at hw
          exact hw.symm
        · simp only [hw]
          rfl
      rw [this]
      exact h
    · exact h

theorem filter_token_le_one (iDToken : ByteArray) :
    ∀ (anchors : List TXOutputTokenAnchor), (anchors.map TXOutputTokenAnchor.iDToken).Nodup →
      (anchors.filter fun (anchor : TXOutputTokenAnchor) => bytesEqual anchor.iDToken iDToken).length ≤ 1
  | [], _ => by simp
  | a :: anchors, h => by
    rw [List.map_cons, List.nodup_cons] at h
    by_cases ha : bytesEqual a.iDToken iDToken
    · simp only [List.filter_cons, ha, ↓reduceIte]
      have : (anchors.filter fun (anchor : TXOutputTokenAnchor) => bytesEqual anchor.iDToken iDToken) = [] := by
        rw [List.filter_eq_nil_iff]
        intro b hb hbe
        simp [bytesEqual_eq] at ha hbe
        exact h.1 (List.mem_map.mpr ⟨b, hb, hbe.trans ha.symm⟩)
      rw [this]
      simp
    · simp only [List.filter_cons, ha]
      exact filter_token_le_one iDToken anchors h.2

theorem winners_le_one (sha256 : ByteArray → ByteArray) (hashBlockBitcoin : ByteArray)
    (anchors : List TXOutputTokenAnchor) (iDToken : ByteArray) :
    ((drawAnchorsWinner sha256 hashBlockBitcoin anchors).filter fun (anchor : TXOutputTokenAnchor) =>
      bytesEqual anchor.iDToken iDToken).length ≤ 1 := by
  rw [drawAnchorsWinner_eq]
  apply filter_token_le_one
  have : ∀ (anchors : List TXOutputTokenAnchor) (winners : List (ByteArray × TXOutputTokenAnchor)),
      (winners.map fun (winner : ByteArray × TXOutputTokenAnchor) => winner.2.iDToken).Nodup →
      ((anchors.foldl (winnerStep sha256 hashBlockBitcoin) winners).map
        fun (winner : ByteArray × TXOutputTokenAnchor) => winner.2.iDToken).Nodup := by
    intro anchors
    induction anchors with
    | nil => intro winners h; exact h
    | cons a anchors ih =>
      intro winners h
      exact ih _ (winnerStep_nodup sha256 hashBlockBitcoin winners a h)
  rw [List.map_map]
  exact this anchors [] (by simp)

theorem Anchoring.of_headers {r : HeaderAnchored} {sha256 : ByteArray → ByteArray} {iDToken : ByteArray}
    {stack : List (ByteArray × List TXOutputTokenAnchor)} {m : Nat} {n n' : NodeForkChoice β σ}
    (ha : Anchoring r sha256 iDToken stack m n) (hh : n'.headers = n.headers) (hb : n'.base = n.base) :
    Anchoring r sha256 iDToken stack m n' :=
  ha.shrink (by rw [hh]; exact fun _ h => h) hb

def Known (n : NodeForkChoice β σ) : Prop :=
  ∀ e ∈ n.blocks, ∃ h ∈ n.headers, h.hash = e.1

theorem known_cutOff (n : NodeForkChoice β σ) (H : HeaderAnchored) : Known (n.cutOff H) := by
  intro e he
  have hb : (n.cutOff H).blocks = n.blocks.filter fun (entry : ByteArray × β) =>
      (n.cutOff H).headers.any fun (remaining : HeaderAnchored) => bytesEqual remaining.hash entry.1 := rfl
  rw [hb, List.mem_filter] at he
  have ⟨h, hh, he'⟩ := List.any_eq_true.mp he.2
  exact ⟨h, hh, by simpa [bytesEqual_eq] using he'⟩

theorem known_foldl_cutOff : ∀ (roots : List HeaderAnchored) (c : NodeForkChoice β σ), Known c → Known (roots.foldl cutOff c)
  | [], _, h => h
  | R :: roots, c, _ => known_foldl_cutOff roots (c.cutOff R) (known_cutOff c R)

theorem known_dropForksDeep (c : NodeForkChoice β σ) (h : Known c) : Known c.dropForksDeep :=
  known_foldl_cutOff _ c h

def measure (c : NodeForkChoice β σ) : Nat :=
  c.headers.length * (c.headers.length + 1) +
    (c.headers.filter fun (h : HeaderAnchored) => decide (c.tip.height < h.height)).length

theorem filter_length_mono {α : Type} (p q : α → Bool) (hqp : ∀ x, q x = true → p x = true) :
    ∀ l : List α, (l.filter q).length ≤ (l.filter p).length
  | [] => by simp
  | x :: l => by
    have ih := filter_length_mono p q hqp l
    by_cases hq : q x = true
    · simp [hq, hqp x hq]
      omega
    · by_cases hp : p x = true
      · simp [hq, hp]
        omega
      · simp [hq, hp]
        omega

theorem filter_length_lt {α : Type} (p q : α → Bool) (hqp : ∀ x, q x = true → p x = true) :
    ∀ (l : List α) (a : α), a ∈ l → p a = true → q a = false → (l.filter q).length < (l.filter p).length
  | [], _, ha, _, _ => by simp at ha
  | x :: l, a, ha, hpa, hqa => by
    rcases List.mem_cons.mp ha with rfl | ha
    · have := filter_length_mono p q hqp l
      simp [hpa, hqa]
      omega
    · have ih := filter_length_lt p q hqp l a ha hpa hqa
      by_cases hq : q x = true
      · simp [hq, hqp x hq]
        omega
      · by_cases hp : p x = true
        · simp [hq, hp]
          omega
        · simp [hq, hp]
          omega

theorem measure_lt_taller {c c' : NodeForkChoice β σ} (hh : c'.headers = c.headers) (hm : c'.tip ∈ c.headers)
    (hgt : c.tip.height < c'.tip.height) : measure c' < measure c := by
  unfold measure
  rw [hh]
  have := filter_length_lt (fun (h : HeaderAnchored) => decide (c.tip.height < h.height))
    (fun (h : HeaderAnchored) => decide (c'.tip.height < h.height))
    (fun x hx => by simp only [decide_eq_true_eq] at hx ⊢; omega) c.headers c'.tip hm (by simp [hgt]) (by simp)
  omega

theorem measure_lt_shorter {c c' : NodeForkChoice β σ} (hl : c'.headers.length < c.headers.length) :
    measure c' < measure c := by
  unfold measure
  have h1 := List.length_filter_le (fun (h : HeaderAnchored) => decide (c'.tip.height < h.height)) c'.headers
  have h2 : (c'.headers.length + 1) * (c'.headers.length + 1) ≤ c.headers.length * (c.headers.length + 1) :=
    Nat.mul_le_mul (by omega) (by omega)
  have h3 : (c'.headers.length + 1) * (c'.headers.length + 1) =
      c'.headers.length * (c'.headers.length + 1) + (c'.headers.length + 1) := Nat.succ_mul _ _
  omega

theorem measure_lt_fuel (c : NodeForkChoice β σ) : measure c < (c.headers.length + 1) * (c.headers.length + 1) := by
  unfold measure
  have h1 := List.length_filter_le (fun (h : HeaderAnchored) => decide (c.tip.height < h.height)) c.headers
  have h3 : (c.headers.length + 1) * (c.headers.length + 1) =
      c.headers.length * (c.headers.length + 1) + (c.headers.length + 1) := Nat.succ_mul _ _
  omega

theorem eq_root_of_height {r : HeaderAnchored} {c : NodeForkChoice β σ} (ht : Tree r c) {x : HeaderAnchored}
    (hx : x ∈ c.headers) (hh : x.height ≤ r.height) : x = r :=
  Classical.byContradiction fun hr => by
    have ⟨p, hp, _, hph, _⟩ := ht.parent hx hr
    have := ht.aboveRoot p hp
    omega

theorem reinstall_validated {r : HeaderAnchored} {accept : σ → HeaderAnchored → β → Except String σ}
    {installAt : HeaderAnchored → σ} {c : NodeForkChoice β σ} (ht : Tree r c) (hv : Validated c accept)
    {T : HeaderAnchored} (hT : T ∈ c.headers) : Validated (c.reinstallWhenForkBelowBase installAt T) accept := by
  rcases reinstall_cases installAt ht hT with ⟨_, he⟩ | ⟨_, B, hBl, _, _, he⟩ | ⟨_, he⟩
  · rw [he]; exact hv
  · rw [he]
    have hBm : B ∈ c.headers := lineage_sub c T hT B hBl
    have ⟨A, hA⟩ := lineage_last c B
    have hl2 := lineage_headers (n := c)
      (n' := ({ c with base := B, stateBase := installAt B, tip := B } : NodeForkChoice β σ)) rfl B
    exact ⟨hBm, A, [], installAt B, hl2.trans hA, rfl⟩
  · rw [he]; exact hv

theorem reinstall_anchoring {r : HeaderAnchored} {sha256 : ByteArray → ByteArray} {iDToken : ByteArray}
    {stack : List (ByteArray × List TXOutputTokenAnchor)} {m : Nat} {accept : σ → HeaderAnchored → β → Except String σ}
    {installAt : HeaderAnchored → σ} {c : NodeForkChoice β σ} (hRoot : r.hashPrevious = none) (ht : Tree r c)
    (ha : Anchoring r sha256 iDToken stack m c) (hv : Validated c accept) {T : HeaderAnchored} (hT : T ∈ c.headers)
    (hgt : c.tip.height < T.height) : Anchoring r sha256 iDToken stack m (c.reinstallWhenForkBelowBase installAt T) := by
  rcases reinstall_cases installAt ht hT with ⟨_, he⟩ | ⟨_, B, hBl, _, hBh, he⟩ | ⟨_, he⟩
  · rw [he]; exact ha
  · rw [he]
    have hBm : B ∈ c.headers := lineage_sub c T hT B hBl
    refine ⟨ha.distinct, ha.rootOff, ha.anchored, ha.ordered, ?_, ha.lengthLe⟩
    by_cases hBr : B = r
    · exact Or.inl hBr
    · right
      have hroot := ht.aboveRoot _ hv.1
      have hm6 : BITCOIN_REORG_MARGIN = 6 := rfl
      have hB6 : 6 ≤ T.height := Classical.byContradiction fun h => hBr (eq_root_of_height ht hBm (by omega))
      have ⟨i, j, hi, hj, hle⟩ := lineage_index hRoot ht ha T hT B hBl hBr
      have := hi.lt
      have := ha.lengthLe
      exact ⟨j, hj, by omega⟩
  · rw [he]; exact ha

theorem walk_rejected {n : NodeForkChoice β σ} {accept : σ → HeaderAnchored → β → Except String σ} {rejected : HeaderAnchored} :
    ∀ (path : List HeaderAnchored) (reached : HeaderAnchored) (state : σ),
      (validatePath.walk n accept reached state path).2.2 = some rejected →
      ∃ stateRejected block error, n.findBlock rejected = some block ∧ accept stateRejected rejected block = .error error
  | [], _, _, h => by simp [validatePath.walk] at h
  | x :: path, reached, state, h => by
    cases hf : n.findBlock x with
    | none => simp [validatePath.walk, hf] at h
    | some block =>
      cases ha : accept state x block with
      | error e =>
        simp only [validatePath.walk, hf, ha, Option.some.injEq] at h
        subst h
        exact ⟨state, block, e, hf, ha⟩
      | ok stateNext =>
        simp only [validatePath.walk, hf, ha] at h
        exact walk_rejected path x stateNext h

theorem round {r : HeaderAnchored} {accept : σ → HeaderAnchored → β → Except String σ} {installAt : HeaderAnchored → σ}
    (fuel : Nat) {c : NodeForkChoice β σ} (ht : Tree r c) (hv : Validated c accept)
    (hne : c.headers.filterMap (c.candidate installAt) ≠ []) :
    ∃ T c', findTallest ((c.headers.filterMap (c.candidate installAt)).map Prod.fst) (fun _ => false) = some T ∧
      T ∈ c.headers ∧ c.tip.height < T.height ∧
      updateTip.loop accept installAt (fuel + 1) c = updateTip.loop accept installAt fuel c' ∧
      Shrinks c c' ∧ Validated c' accept ∧ measure c' < measure c ∧ c'.tip ∈ c.lineage T ∧
      c'.base = (c.reinstallWhenForkBelowBase installAt T).base ∧
      c'.stateBase = (c.reinstallWhenForkBelowBase installAt T).stateBase ∧ (Known c → Known c') ∧
      ∀ x ∈ c.headers, x ∉ c'.headers → ∃ y ∈ c.lineage x, ∃ stateRejected block error,
        c.findBlock y = some block ∧ accept stateRejected y block = .error error := by
  rw [loop_succ]
  split
  · next hT =>
    have := findTallest_none hT
    rw [List.map_eq_nil_iff] at this
    exact absurd this hne
  · next T hT =>
    have ⟨hTm, _⟩ := findTallest_some hT
    have ⟨⟨T', p0⟩, hTc, hT'⟩ := List.mem_map.mp hTm
    simp only at hT'
    subst hT'
    split
    · next hfind =>
      rw [List.find?_eq_none] at hfind
      exact absurd (by simp [bytesEqual_eq]) (hfind _ hTc)
    · next t' path hfind =>
      have htc := List.mem_of_find?_eq_some hfind
      have hth : t'.hash = T'.hash := by simpa [bytesEqual_eq] using List.find?_some hfind
      have ⟨ht'm, ht'gt, _, hp, hall⟩ := mem_candidates htc
      have ⟨hTH, _, _, _, _⟩ := mem_candidates hTc
      have he := eq_of_hash_eq ht.unique ht'm hTH hth
      subst he
      have hRh := reinstall_headers c installAt t'
      have hvR : Validated (c.reinstallWhenForkBelowBase installAt t') accept := reinstall_validated ht hv ht'm
      refine ⟨t', ?_⟩
      generalize hRdef : c.reinstallWhenForkBelowBase installAt t' = R at hp hRh hvR ⊢
      have htR : Tree r R := ht.of_headers hRh.1
      have hlR : ∀ x, R.lineage x = c.lineage x := lineage_headers hRh.1
      have hfbR : ∀ s, R.findBlock s = c.findBlock s := fun s => by unfold findBlock; rw [hRh.2]
      have ht'R : t' ∈ R.headers := by rw [hRh.1]; exact ht'm
      have hbase := hvR.base_mem
      have ⟨A, hA⟩ := lineage_of_getPathFromBase htR ht'R hbase hp
      have hallR : ∀ s ∈ path, (R.findBlock s).isSome := fun s hs => by rw [hfbR]; exact hall s hs
      have ⟨pre, post, s, hpath, hacc, hw⟩ := validate_walk (n := R) (accept := accept) path R.base R.stateBase hallR
      have hval : R.validatePath accept path = _ := hw
      rw [hval]
      simp only
      subst hpath
      have hreach := lineage_getLast R hA
      have hrm : (R.base :: pre).getLast (List.cons_ne_nil _ _) ∈ R.headers :=
        lineage_sub R t' ht'R _ (by rw [hA]; exact List.mem_append_right _ (by
          have := List.getLast_mem (List.cons_ne_nil R.base pre)
          simp only [List.mem_cons, List.mem_append] at this ⊢
          rcases this with h | h
          · exact Or.inl h
          · exact Or.inr (Or.inl h)))
      let c1 : NodeForkChoice β σ := { R with tip := (R.base :: pre).getLast (List.cons_ne_nil _ _) }
      have hs1 : Shrinks R c1 := shrinks_of_eq rfl rfl
      have hsc : Shrinks c c1 := shrinks_of_eq hRh.1 hRh.2
      have hv1 : Validated c1 accept := by
        refine ⟨hrm, A, pre, s, ?_, Accepts.congr (fun x hx => hs1.blocks x ?_) hacc⟩
        · show c1.lineage ((R.base :: pre).getLast (List.cons_ne_nil _ _)) = A ++ R.base :: pre
          rw [hs1.lineage htR _ hrm, hreach]
        · exact lineage_sub R _ hrm x (by rw [hreach]; simp [hx])
      have htipT : c1.tip ∈ c.lineage t' := by
        rw [← hlR t', hA]
        show (R.base :: pre).getLast (List.cons_ne_nil _ _) ∈ A ++ R.base :: (pre ++ _)
        have := List.getLast_mem (List.cons_ne_nil R.base pre)
        simp only [List.mem_cons, List.mem_append] at this ⊢
        rcases this with h | h
        · exact Or.inr (Or.inl h)
        · exact Or.inr (Or.inr (Or.inl h))
      have hk1 : Known c → Known c1 := fun hk e he => by
        have ⟨h, hh, hhe⟩ := hk e (by rw [← hRh.2]; exact he)
        exact ⟨h, by show h ∈ R.headers; rw [hRh.1]; exact hh, hhe⟩
      cases post with
      | nil =>
        have hrT : (R.base :: pre).getLast (List.cons_ne_nil _ _) = t' := by
          apply eq_of_lineage_eq R
          rw [hreach, hA]
          simp
        refine ⟨c1, hT, ht'm, ht'gt, rfl, hsc, hv1, ?_, htipT, rfl, rfl, hk1, fun x hx hn => ?_⟩
        rotate_left
        · exact absurd (by show x ∈ R.headers; rw [hRh.1]; exact hx) hn
        have hc1t : c1.tip = t' := hrT
        refine measure_lt_taller (c := c) (c' := c1) hRh.1 (by rw [hc1t]; exact ht'm) (by rw [hc1t]; exact ht'gt)
      | cons hd post' =>
        have hdm : hd ∈ R.headers := lineage_sub R t' ht'R hd (by rw [hA]; simp)
        have hA' : R.lineage t' = (A ++ R.base :: pre) ++ hd :: post' := by rw [hA]; simp
        have hlhd := lineage_prefix R t' _ hd post' hA'
        have hlt : ((R.base :: pre).getLast (List.cons_ne_nil _ _)).height < hd.height := by
          have hmem : (R.base :: pre).getLast (List.cons_ne_nil _ _) ∈ R.lineage hd := by
            rw [hlhd, ← hreach]
            exact List.mem_append_left _ (mem_lineage_self R _)
          refine (lineage_height R hd _ hmem).2 fun he => ?_
          have hnd := lineage_nodup R hd
          rw [hlhd, List.nodup_append] at hnd
          have : hd ∈ A ++ R.base :: pre := by
            rw [← he, ← hreach]
            exact mem_lineage_self R _
          exact hnd.2.2 hd this hd (by simp) rfl
        have ht1 := hs1.tree htR
        have hkeep : c1.tip ∈ (c1.cutOff hd).headers := by
          refine cutOff_keeps ht1 hd hrm fun a ha hah => ?_
          rw [hs1.lineage htR _ hrm] at ha
          have ham : a ∈ R.headers := lineage_sub R _ hrm a ha
          have := eq_of_hash_eq htR.unique ham hdm hah
          subst this
          have := (lineage_height R _ a ha).1
          omega
        have hs2 := shrinks_cutOff ht1 hd
        refine ⟨c1.cutOff hd, hT, ht'm, ht'gt, rfl, hsc.trans hs2, hs2.validated ht1 hv1 rfl rfl rfl hkeep, ?_, htipT,
          rfl, rfl, fun _ => known_cutOff c1 hd, fun x hx hn => ?_⟩
        rotate_left
        · have hx1 : x ∈ c1.headers := by show x ∈ R.headers; rw [hRh.1]; exact hx
          have hd' : Desc c1.headers hd.hash x :=
            Classical.byContradiction fun h => hn ((cutOff_spec ht1 hd).2.1 x hx1 h)
          have ⟨y, hy, hyh⟩ := desc_lineage ht1 hd' hx1
          have hym : y ∈ c1.headers := lineage_sub c1 x hx1 y hy
          have hyd := eq_of_hash_eq ht1.unique hym hdm hyh
          subst hyd
          have hrej : (validatePath.walk R accept R.base R.stateBase (pre ++ y :: post')).2.2 = some y := by
            rw [hw]; rfl
          have ⟨sr, b, e, hfb, hae⟩ := walk_rejected (n := R) (accept := accept) _ _ _ hrej
          refine ⟨y, ?_, sr, b, e, by rw [← hfbR]; exact hfb, hae⟩
          rw [← hlR x, ← hs1.lineage htR x hx1]
          exact hy
        have hn : hd ∉ (c1.cutOff hd).headers := fun h => (cutOff_spec ht1 hd).2.2.2 hd h rfl
        have hlen := length_lt_of_sublist hs2.sub hdm hn
        have hc1 : c1.headers.length = c.headers.length := by
          show R.headers.length = c.headers.length
          rw [hRh.1]
        exact measure_lt_shorter (by omega)

theorem loop_spec {r : HeaderAnchored} {sha256 : ByteArray → ByteArray} {iDToken : ByteArray}
    {stack : List (ByteArray × List TXOutputTokenAnchor)} {m : Nat} {accept : σ → HeaderAnchored → β → Except String σ}
    {installAt : HeaderAnchored → σ} (hRoot : r.hashPrevious = none) :
    ∀ (fuel : Nat) (c : NodeForkChoice β σ), Tree r c → Anchoring r sha256 iDToken stack m c → Validated c accept →
      Known c → (Longest c installAt ∨ measure c < fuel) →
      Shrinks c (updateTip.loop accept installAt fuel c) ∧
        Anchoring r sha256 iDToken stack m (updateTip.loop accept installAt fuel c) ∧
        Validated (updateTip.loop accept installAt fuel c) accept ∧
        Longest (updateTip.loop accept installAt fuel c) installAt ∧ Known (updateTip.loop accept installAt fuel c)
  | 0, c, ht, ha, hv, hk, hl => by
    rw [loop_zero]
    have hlong : Longest c installAt := hl.elim id fun h => absurd h (Nat.not_lt_zero _)
    have ⟨hs, _, h2, _, _, hv', hlp⟩ := dropForksDeep_spec ht hv
    exact ⟨hs, ha.shrink hs.sub.subset h2, hv', hlp installAt hlong, known_dropForksDeep c hk⟩
  | fuel + 1, c, ht, ha, hv, hk, hl => by
    by_cases hne : c.headers.filterMap (c.candidate installAt) = []
    · have hlong := candidates_nil_iff.mp hne
      have heq : updateTip.loop accept installAt (fuel + 1) c = c.dropForksDeep := by
        rw [loop_succ, hne]
        rfl
      rw [heq]
      have ⟨hs, _, h2, _, _, hv', hlp⟩ := dropForksDeep_spec ht hv
      exact ⟨hs, ha.shrink hs.sub.subset h2, hv', hlp installAt hlong, known_dropForksDeep c hk⟩
    · obtain ⟨T, c', _, hTm, hTgt, heq, hs, hv', hμ, _, hb, _, hkc, _⟩ := round (accept := accept) fuel ht hv hne
      rw [heq]
      have haR := reinstall_anchoring (accept := accept) (installAt := installAt) hRoot ht ha hv hTm hTgt
      have ha' : Anchoring r sha256 iDToken stack m c' :=
        haR.shrink (by rw [(reinstall_headers c installAt T).1]; exact hs.sub.subset) hb
      have hμ' : measure c' < fuel := by
        rcases hl with h' | h'
        · exact absurd (candidates_nil_iff.mpr h') hne
        · omega
      have ⟨hs2, ha2, hv2, hl2, hk2⟩ := loop_spec (accept := accept) (installAt := installAt) hRoot fuel c' (hs.tree ht) ha' hv' (hkc hk) (Or.inr hμ')
      exact ⟨hs.trans hs2, ha2, hv2, hl2, hk2⟩

theorem walk_accepts {n : NodeForkChoice β σ} {accept : σ → HeaderAnchored → β → Except String σ} :
    ∀ {state stateEnd : σ} {path : List HeaderAnchored} (reached : HeaderAnchored),
      Accepts n accept state path stateEnd → (validatePath.walk n accept reached state path).2.1 = stateEnd
  | _, _, [], _, h => by simp only [validatePath.walk]; exact h.symm
  | _, _, x :: _, _, ⟨block, stateNext, hf, ha, hr⟩ => by
    simp only [validatePath.walk, hf, ha]
    exact walk_accepts x hr

theorem mem_dropWhile_of {α : Type} (p : α → Bool) {x : α} : ∀ {l : List α}, x ∈ l → p x = false → x ∈ l.dropWhile p
  | [], hx, _ => by simp at hx
  | a :: l, hx, hp => by
    by_cases ha : p a
    · rw [List.dropWhile_cons_of_pos ha]
      rcases List.mem_cons.mp hx with rfl | hx
      · rw [hp] at ha; cases ha
      · exact mem_dropWhile_of p hx hp
    · rw [List.dropWhile_cons_of_neg ha]
      exact hx

theorem nodup_split_unique {α : Type} {x : α} : ∀ {A A' B B' : List α}, (A ++ x :: B).Nodup →
    A ++ x :: B = A' ++ x :: B' → A = A' ∧ B = B'
  | [], [], _, _, _, h => by simp at h; exact ⟨rfl, h⟩
  | [], _ :: _, _, _, hn, h => by
    simp only [List.nil_append, List.cons_append, List.cons.injEq] at h
    obtain ⟨rfl, rfl⟩ := h
    simp at hn
  | _ :: _, [], _, _, hn, h => by
    simp only [List.nil_append, List.cons_append, List.cons.injEq] at h
    obtain ⟨rfl, rfl⟩ := h
    simp at hn
  | _ :: _, _ :: _, _, _, hn, h => by
    simp only [List.cons_append, List.cons.injEq] at h
    obtain ⟨rfl, h⟩ := h
    have ⟨h1, h2⟩ := nodup_split_unique (List.nodup_cons.mp hn).2 h
    exact ⟨by rw [h1], h2⟩

theorem Accepts.blocks {n : NodeForkChoice β σ} {accept : σ → HeaderAnchored → β → Except String σ} :
    ∀ {state stateEnd : σ} {path : List HeaderAnchored}, Accepts n accept state path stateEnd →
      ∀ x ∈ path, (n.findBlock x).isSome
  | _, _, [], _, _, hx => by simp at hx
  | _, _, _ :: _, ⟨_, _, hf, _, hr⟩, x, hx => by
    rcases List.mem_cons.mp hx with rfl | hx
    · rw [hf]; rfl
    · exact Accepts.blocks hr x hx

theorem walk_congr {n n' : NodeForkChoice β σ} (hh : n'.headers = n.headers) :
    ∀ fuel x acc, getAncestors.walk n' fuel x acc = getAncestors.walk n fuel x acc
  | 0, _, _ => rfl
  | fuel + 1, x, acc => by
    have hf : n'.findPrevious x = n.findPrevious x := by unfold findPrevious findHeader; rw [hh]
    simp only [getAncestors.walk, hf, walk_congr hh fuel]

theorem getAncestors_congr {n n' : NodeForkChoice β σ} (hh : n'.headers = n.headers) (x : HeaderAnchored) :
    n'.getAncestors x = n.getAncestors x := by
  unfold getAncestors
  rw [hh, walk_congr hh]

theorem mem_path_of_height (n : NodeForkChoice β σ) {x b s : HeaderAnchored} {A P : List HeaderAnchored}
    (hl : n.lineage x = A ++ b :: P) (hs : s ∈ n.lineage x) (hgt : b.height < s.height) : s ∈ P := by
  have hb := lineage_prefix n x A b P hl
  rw [hl] at hs
  rcases List.mem_append.mp hs with hs | hs
  · have := (lineage_height n b s (by rw [hb]; simp [hs])).1
    omega
  · rcases List.mem_cons.mp hs with rfl | hs
    · omega
    · exact hs

theorem getPathFromBase_of_mem_path {r : HeaderAnchored} {n : NodeForkChoice β σ} (ht : Tree r n) {x s : HeaderAnchored}
    (hx : x ∈ n.headers) {A P : List HeaderAnchored} (hl : n.lineage x = A ++ n.base :: P) (hs : s ∈ P) :
    ∃ P1 P2, P = P1 ++ s :: P2 ∧ n.lineage s = A ++ n.base :: (P1 ++ [s]) ∧ n.getPathFromBase s = some (P1 ++ [s]) := by
  obtain ⟨P1, P2, rfl⟩ := List.append_of_mem hs
  have hl' : n.lineage x = (A ++ n.base :: P1) ++ s :: P2 := by rw [hl]; simp
  have hls' : n.lineage s = A ++ n.base :: (P1 ++ [s]) := by rw [lineage_prefix n x _ s P2 hl']; simp
  have hsm : s ∈ n.headers := lineage_sub n x hx s (by rw [hl']; simp)
  exact ⟨P1, P2, rfl, hls', getPathFromBase_of_lineage ht hsm hls'⟩

theorem path_blocks {r : HeaderAnchored} {c : NodeForkChoice β σ} {accept : σ → HeaderAnchored → β → Except String σ}
    (ht : Tree r c) (hv : Validated c accept) {h : HeaderAnchored} (hh : h ∈ c.headers)
    (hfork : ((c.getPathFromFork h).all fun (step : HeaderAnchored) => (c.findBlock step).isSome) = true)
    {path : List HeaderAnchored} (hp : c.getPathFromBase h = some path) : ∀ s ∈ path, (c.findBlock s).isSome := by
  intro s hs
  have ⟨A, hA⟩ := lineage_of_getPathFromBase ht hh hv.base_mem hp
  have hsl : s ∈ c.lineage h := by rw [hA]; simp [hs]
  cases hanc : c.isAncestorOfTip s with
  | false =>
    have hsf : s ∈ c.getPathFromFork h := by
      unfold getPathFromFork
      rw [getAncestors_eq ht hh]
      exact mem_dropWhile_of _ hsl hanc
    exact List.all_eq_true.mp hfork s hsf
  | true =>
    have ⟨htip, _, _, _, hl, hacc⟩ := hv
    have ⟨a, ha, hah⟩ := (isAncestorOfTip_iff ht htip s).mp hanc
    have hsm : s ∈ c.headers := lineage_sub c h hh s hsl
    have has := eq_of_hash_eq ht.unique (lineage_sub c c.tip htip a ha) hsm hah
    have hst : s ∈ c.lineage c.tip := has ▸ ha
    have ⟨_, _, _, hls, _⟩ := getPathFromBase_of_mem_path ht hh hA hs
    have hbs : c.base ∈ c.lineage s := by rw [hls]; simp
    have hnd := lineage_nodup c h
    rw [hA, List.nodup_append] at hnd
    have hne : c.base ≠ s := fun he => (List.nodup_cons.mp hnd.2.1).1 (he ▸ hs)
    have hgt := (lineage_height c s c.base hbs).2 hne
    exact Accepts.blocks hacc s (mem_path_of_height c hl hst hgt)

theorem advanceBase_of_not {c : NodeForkChoice β σ} {accept : σ → HeaderAnchored → β → Except String σ}
    (hc : ¬(c.base.height + COUNT_MAX_BLOCKS_STORED < c.tip.height)) : c.advanceBase accept = c := by
  unfold advanceBase
  simp only [hc, ↓reduceIte]

theorem advanceBase_far {c : NodeForkChoice β σ} {accept : σ → HeaderAnchored → β → Except String σ}
    (hc : c.base.height + COUNT_MAX_BLOCKS_STORED < c.tip.height) :
    c.advanceBase accept =
      match (c.getAncestors c.tip).find? fun (ancestor : HeaderAnchored) =>
        ancestor.height == c.tip.height - COUNT_MAX_BLOCKS_STORED with
      | some baseNew =>
        match c.getPathFromBase baseNew with
        | some path => { c with base := baseNew, stateBase := (c.validatePath accept path).2.1 }
        | none => c
      | none => c := by
  unfold advanceBase
  simp only [hc, ↓reduceIte]
  rfl

theorem advanceBase_cases (c : NodeForkChoice β σ) (accept : σ → HeaderAnchored → β → Except String σ) :
    c.advanceBase accept = c ∨ ∃ baseNew path, c.base.height + COUNT_MAX_BLOCKS_STORED < c.tip.height ∧
      baseNew ∈ c.getAncestors c.tip ∧ baseNew.height = c.tip.height - COUNT_MAX_BLOCKS_STORED ∧
      c.getPathFromBase baseNew = some path ∧
      c.advanceBase accept = { c with base := baseNew, stateBase := (c.validatePath accept path).2.1 } := by
  by_cases hc : c.base.height + COUNT_MAX_BLOCKS_STORED < c.tip.height
  · rw [advanceBase_far hc]
    cases hf : (c.getAncestors c.tip).find? fun (ancestor : HeaderAnchored) =>
        ancestor.height == c.tip.height - COUNT_MAX_BLOCKS_STORED with
    | none => exact Or.inl rfl
    | some baseNew =>
      dsimp only
      cases hp : c.getPathFromBase baseNew with
      | none => exact Or.inl rfl
      | some path =>
        have hh := List.find?_some hf
        simp only [beq_iff_eq] at hh
        exact Or.inr ⟨baseNew, path, hc, List.mem_of_find?_eq_some hf, hh, hp, rfl⟩
  · exact Or.inl (advanceBase_of_not hc)

theorem advanceBase_eq (c : NodeForkChoice β σ) (accept : σ → HeaderAnchored → β → Except String σ) :
    ∃ base stateBase, c.advanceBase accept = { c with base := base, stateBase := stateBase } := by
  rcases advanceBase_cases c accept with h | ⟨baseNew, _, _, _, _, _, h⟩
  · exact ⟨c.base, c.stateBase, h⟩
  · exact ⟨baseNew, _, h⟩

theorem advanceBase_headers (c : NodeForkChoice β σ) (accept : σ → HeaderAnchored → β → Except String σ) :
    (c.advanceBase accept).headers = c.headers := by
  obtain ⟨_, _, h⟩ := advanceBase_eq c accept
  rw [h]

theorem advanceBase_blocks (c : NodeForkChoice β σ) (accept : σ → HeaderAnchored → β → Except String σ) :
    (c.advanceBase accept).blocks = c.blocks := by
  obtain ⟨_, _, h⟩ := advanceBase_eq c accept
  rw [h]

theorem advanceBase_tip (c : NodeForkChoice β σ) (accept : σ → HeaderAnchored → β → Except String σ) :
    (c.advanceBase accept).tip = c.tip := by
  obtain ⟨_, _, h⟩ := advanceBase_eq c accept
  rw [h]

theorem advanceBase_idem (c : NodeForkChoice β σ) (accept : σ → HeaderAnchored → β → Except String σ) :
    (c.advanceBase accept).advanceBase accept = c.advanceBase accept := by
  rcases advanceBase_cases c accept with h | ⟨baseNew, path, hc, _, hh, _, h⟩
  · rw [h]
    exact h
  · rw [h]
    refine advanceBase_of_not ?_
    show ¬(baseNew.height + COUNT_MAX_BLOCKS_STORED < c.tip.height)
    omega

theorem advanceBase_validated {r : HeaderAnchored} {c : NodeForkChoice β σ} {accept : σ → HeaderAnchored → β → Except String σ}
    (ht : Tree r c) (hv : Validated c accept) : Validated (c.advanceBase accept) accept := by
  rcases advanceBase_cases c accept with h | ⟨B, path, _, hB, _, hp, h⟩
  · rw [h]
    exact hv
  · rw [h]
    have ⟨htip, A0, P, stateTip, hl, hacc⟩ := hv
    rw [getAncestors_eq ht htip] at hB
    have hBm : B ∈ c.headers := lineage_sub c c.tip htip B hB
    have ⟨A1, hA1⟩ := lineage_of_getPathFromBase ht hBm hv.base_mem hp
    obtain ⟨X, Y, hXY⟩ := List.append_of_mem hB
    have hXB := lineage_prefix c c.tip X B Y hXY
    have hlB : c.lineage c.tip = c.lineage B ++ Y := by rw [hXY, hXB]; simp
    have hl2 : c.lineage c.tip = A1 ++ c.base :: (path ++ Y) := by rw [hlB, hA1]; simp
    have hnd := lineage_nodup c c.tip
    rw [hl] at hnd
    have ⟨_, hP⟩ := nodup_split_unique hnd (hl.symm.trans hl2)
    rw [hP] at hacc
    have ⟨stateMid, h1, h2⟩ := Accepts.append.mp hacc
    have hmid : (c.validatePath accept path).2.1 = stateMid := walk_accepts c.base h1
    refine ⟨htip, X, Y, stateTip, ?_, ?_⟩
    · exact (lineage_headers (n := c) (n' := { c with base := B, stateBase := (c.validatePath accept path).2.1 }) rfl c.tip).trans hXY
    · show Accepts _ accept (c.validatePath accept path).2.1 Y stateTip
      rw [hmid]
      exact Accepts.congr (n := c) (fun _ _ => rfl) h2

theorem advanceBase_anchoring {r : HeaderAnchored} {sha256 : ByteArray → ByteArray} {iDToken : ByteArray}
    {stack : List (ByteArray × List TXOutputTokenAnchor)} {m : Nat} {c : NodeForkChoice β σ}
    {accept : σ → HeaderAnchored → β → Except String σ} (hRoot : r.hashPrevious = none) (ht : Tree r c)
    (ha : Anchoring r sha256 iDToken stack m c) (hv : Validated c accept) :
    Anchoring r sha256 iDToken stack m (c.advanceBase accept) := by
  rcases advanceBase_cases c accept with h | ⟨B, _, hc, hB, hBh, _, h⟩
  · rw [h]
    exact ha
  · rw [h]
    have htip := hv.1
    rw [getAncestors_eq ht htip] at hB
    have hbr := ht.aboveRoot c.base hv.base_mem
    have hBr : B ≠ r := by
      intro he
      rw [he] at hBh
      omega
    have ⟨i, j, hi, hj, hle⟩ := lineage_index hRoot ht ha c.tip htip B hB hBr
    have hil := hi.lt
    have hlen := ha.lengthLe
    have hC : COUNT_MAX_BLOCKS_STORED = 2054 := rfl
    exact ⟨ha.distinct, ha.rootOff, ha.anchored, ha.ordered, Or.inr ⟨j, hj, by omega⟩, ha.lengthLe⟩

theorem advanceBase_longest {r : HeaderAnchored} {c : NodeForkChoice β σ} {accept : σ → HeaderAnchored → β → Except String σ}
    {installAt : HeaderAnchored → σ} (ht : Tree r c) (hv : Validated c accept) (hl : Longest c installAt) :
    Longest (c.advanceBase accept) installAt := by
  rcases advanceBase_cases c accept with h | ⟨B, path, _, hB, _, hpB, h⟩
  · rw [h]
    exact hl
  · rw [h]
    intro x hx hgt hfork q hq
    have htip := hv.1
    have hA : ∀ y, ({ c with base := B, stateBase := (c.validatePath accept path).2.1 } : NodeForkChoice β σ).getAncestors y =
        c.getAncestors y := getAncestors_congr rfl
    have hfk : ({ c with base := B, stateBase := (c.validatePath accept path).2.1 } : NodeForkChoice β σ).getPathFromFork x =
        c.getPathFromFork x := by
      unfold getPathFromFork isAncestorOfTip
      rw [hA, hA]
    rw [hfk] at hfork
    have hpx : c.getPathFromBase x = none := by
      cases hp0 : c.getPathFromBase x with
      | none => rfl
      | some p0 =>
        exfalso
        have hr : c.reinstallWhenForkBelowBase installAt x = c := by
          unfold reinstallWhenForkBelowBase
          rw [hp0]
        have ⟨s, hs, hsn⟩ := hl x hx hgt hfork p0 (by rw [hr]; exact hp0)
        have := path_blocks ht hv hx hfork hp0 s hs
        rw [hsn] at this
        cases this
    have hpx' : ({ c with base := B, stateBase := (c.validatePath accept path).2.1 } : NodeForkChoice β σ).getPathFromBase x =
        none := by
      cases hp1 : ({ c with base := B, stateBase := (c.validatePath accept path).2.1 } : NodeForkChoice β σ).getPathFromBase x with
      | none => rfl
      | some p1 =>
        exfalso
        rw [getAncestors_eq ht htip] at hB
        have hBm : B ∈ c.headers := lineage_sub c c.tip htip B hB
        have ⟨A1, hA1⟩ := lineage_of_getPathFromBase ht hBm hv.base_mem hpB
        have ⟨A2, hA2⟩ := lineage_of_getPathFromBase
          (ht.of_headers (n' := { c with base := B, stateBase := (c.validatePath accept path).2.1 }) rfl) hx hBm hp1
        rw [lineage_headers (n := c) (n' := { c with base := B, stateBase := (c.validatePath accept path).2.1 }) rfl] at hA2
        have hxB := lineage_prefix c x A2 B p1 hA2
        have hbB : c.base ∈ A2 ++ [B] := by rw [← hxB, hA1]; simp
        have hbx : c.base ∈ c.lineage x := by
          rw [hA2]
          rcases List.mem_append.mp hbB with h1 | h1
          · exact List.mem_append_left _ h1
          · simp only [List.mem_singleton] at h1
            rw [h1]
            simp
        obtain ⟨U, V, hUV⟩ := List.append_of_mem hbx
        rw [getPathFromBase_of_lineage ht hx hUV] at hpx
        cases hpx
    have hR : ({ c with base := B, stateBase := (c.validatePath accept path).2.1 } : NodeForkChoice β σ).reinstallWhenForkBelowBase
        installAt x = c.reinstallWhenForkBelowBase installAt x ∨
        ({ c with base := B, stateBase := (c.validatePath accept path).2.1 } : NodeForkChoice β σ).reinstallWhenForkBelowBase
          installAt x = { c with base := B, stateBase := (c.validatePath accept path).2.1 } := by
      unfold reinstallWhenForkBelowBase
      rw [hpx, hpx', hA]
      cases (c.getAncestors x).find? fun (ancestor : HeaderAnchored) => ancestor.height == x.height - BITCOIN_REORG_MARGIN with
      | none => exact Or.inr rfl
      | some _ => exact Or.inl rfl
    rcases hR with hR | hR
    · rw [hR] at hq
      exact hl x hx hgt hfork q hq
    · rw [hR, hpx'] at hq
      cases hq

theorem advanceBase_spec {r : HeaderAnchored} {sha256 : ByteArray → ByteArray} {iDToken : ByteArray}
    {stack : List (ByteArray × List TXOutputTokenAnchor)} {m : Nat} {accept : σ → HeaderAnchored → β → Except String σ}
    {installAt : HeaderAnchored → σ} (hRoot : r.hashPrevious = none) {c : NodeForkChoice β σ} (ht : Tree r c)
    (ha : Anchoring r sha256 iDToken stack m c) (hv : Validated c accept) (hl : Longest c installAt) (hk : Known c) :
    Shrinks c (c.advanceBase accept) ∧ Anchoring r sha256 iDToken stack m (c.advanceBase accept) ∧
      Validated (c.advanceBase accept) accept ∧ Longest (c.advanceBase accept) installAt ∧ Known (c.advanceBase accept) := by
  refine ⟨shrinks_of_eq (advanceBase_headers c accept) (advanceBase_blocks c accept), advanceBase_anchoring hRoot ht ha hv,
    advanceBase_validated ht hv, advanceBase_longest ht hv hl, fun e he => ?_⟩
  rw [advanceBase_blocks] at he
  rw [advanceBase_headers]
  exact hk e he

theorem settled_of_fixed {r : HeaderAnchored} {c : NodeForkChoice β σ} {accept : σ → HeaderAnchored → β → Except String σ}
    (ht : Tree r c) (hv : Validated c accept) (hfix : c.advanceBase accept = c) :
    c.tip.height ≤ c.base.height + COUNT_MAX_BLOCKS_STORED := by
  refine Nat.le_of_not_lt fun hc => ?_
  have ⟨htip, _, _, _, hl, _⟩ := hv
  have hbr := ht.aboveRoot c.base hv.base_mem
  have ⟨y, hy, hyh⟩ := lineage_heights ht c.tip htip (c.tip.height - COUNT_MAX_BLOCKS_STORED) (by omega) (by omega)
  rw [advanceBase_far hc] at hfix
  cases hf : (c.getAncestors c.tip).find? fun (ancestor : HeaderAnchored) =>
      ancestor.height == c.tip.height - COUNT_MAX_BLOCKS_STORED with
  | none =>
    have := List.find?_eq_none.mp hf y (by rw [getAncestors_eq ht htip]; exact hy)
    simp [hyh] at this
  | some B =>
    rw [hf] at hfix
    dsimp only at hfix
    have hBm : B ∈ c.lineage c.tip := by rw [← getAncestors_eq ht htip]; exact List.mem_of_find?_eq_some hf
    have hBh := List.find?_some hf
    simp only [beq_iff_eq] at hBh
    have ⟨_, _, _, _, hpB⟩ := getPathFromBase_of_mem_path ht htip hl (mem_path_of_height c hl hBm (by omega))
    rw [hpB] at hfix
    dsimp only at hfix
    have hb := congrArg NodeForkChoice.base hfix
    simp only at hb
    rw [hb] at hBh
    omega

theorem updateTip_spec {r : HeaderAnchored} {sha256 : ByteArray → ByteArray} {iDToken : ByteArray}
    {stack : List (ByteArray × List TXOutputTokenAnchor)} {m : Nat} {accept : σ → HeaderAnchored → β → Except String σ}
    {installAt : HeaderAnchored → σ} (hRoot : r.hashPrevious = none) {c : NodeForkChoice β σ} (ht : Tree r c)
    (ha : Anchoring r sha256 iDToken stack m c) (hv : Validated c accept) (hk : Known c) :
    Shrinks c (c.updateTip accept installAt) ∧ Anchoring r sha256 iDToken stack m (c.updateTip accept installAt) ∧
      Validated (c.updateTip accept installAt) accept ∧ Longest (c.updateTip accept installAt) installAt ∧
      Known (c.updateTip accept installAt) := by
  have ⟨hs, ha', hv', hl', hk'⟩ := loop_spec (accept := accept) (installAt := installAt) hRoot _ c ht ha hv hk
    (Or.inr (measure_lt_fuel c))
  have ⟨hs2, ha2, hv2, hl2, hk2⟩ := advanceBase_spec hRoot (hs.tree ht) ha' hv' hl' hk'
  exact ⟨hs.trans hs2, ha2, hv2, hl2, hk2⟩

theorem updateTip_idem {accept : σ → HeaderAnchored → β → Except String σ} {installAt : HeaderAnchored → σ}
    (c : NodeForkChoice β σ) : (c.updateTip accept installAt).advanceBase accept = c.updateTip accept installAt :=
  advanceBase_idem _ accept

theorem updateTip_of_longest {accept : σ → HeaderAnchored → β → Except String σ} {installAt : HeaderAnchored → σ}
    {c : NodeForkChoice β σ} (h : Longest c installAt) : c.updateTip accept installAt = c.dropForksDeep.advanceBase accept := by
  show (updateTip.loop accept installAt ((c.headers.length + 1) * (c.headers.length + 1)) c).advanceBase accept =
    c.dropForksDeep.advanceBase accept
  have h3 : (c.headers.length + 1) * (c.headers.length + 1) =
      (c.headers.length * (c.headers.length + 1) + c.headers.length) + 1 := by
    rw [Nat.succ_mul]
    omega
  rw [h3, loop_succ, candidates_nil_iff.mpr h]
  rfl

theorem reinstall_exactly {r : HeaderAnchored} {accept : σ → HeaderAnchored → β → Except String σ}
    {installAt : HeaderAnchored → σ} (fuel : Nat) {c : NodeForkChoice β σ} (ht : Tree r c) (hv : Validated c accept)
    (tallest : HeaderAnchored)
    (hT : findTallest ((c.headers.filterMap (c.candidate installAt)).map Prod.fst) (fun _ => false) = some tallest) :
    ∃ c', updateTip.loop accept installAt (fuel + 1) c = updateTip.loop accept installAt fuel c' ∧
      Validated c' accept ∧ c'.tip ∈ c.getAncestors tallest ∧
      (c.getPathFromBase tallest = none →
        c'.base ∈ c.getAncestors tallest ∧ c'.base.height = tallest.height - BITCOIN_REORG_MARGIN ∧
        c'.stateBase = installAt c'.base ∧ c'.base ∈ c'.getAncestors c'.tip) ∧
      (c.getPathFromBase tallest ≠ none → c'.base = c.base ∧ c'.stateBase = c.stateBase) := by
  have hne : c.headers.filterMap (c.candidate installAt) ≠ [] := by
    intro h
    rw [h] at hT
    cases hT
  obtain ⟨T, c', hT', hTm, _, heq, hs, hv', _, htip, hb, hsb, _⟩ := round (accept := accept) fuel ht hv hne
  rw [hT] at hT'
  cases hT'
  have hc'm := hv'.1
  have ⟨_, A, path, _, hl, _⟩ := hv'
  have hbt : c'.base ∈ c'.getAncestors c'.tip := by
    rw [getAncestors_eq (hs.tree ht) hc'm, hl]
    simp
  refine ⟨c', heq, hv', by rw [getAncestors_eq ht hTm]; exact htip, ?_, ?_⟩
  · intro hno
    rcases reinstall_cases installAt ht hTm with ⟨hsome, _⟩ | ⟨_, B, _, hBa, hBh, he⟩ | ⟨_, he⟩
    · exact absurd hno hsome
    · rw [he] at hb hsb
      refine ⟨hb ▸ hBa, hb ▸ hBh, by rw [hsb, hb], hbt⟩
    · exfalso
      have hTex := (List.mem_map.mp (findTallest_some hT).1)
      have ⟨⟨T0, p0⟩, hTc, hT0⟩ := hTex
      simp only at hT0
      subst hT0
      have ⟨_, _, _, hp, _⟩ := mem_candidates hTc
      rw [he, hno] at hp
      cases hp
  · intro hsome
    rcases reinstall_cases installAt ht hTm with ⟨_, he⟩ | ⟨hno, _⟩ | ⟨hno, _⟩
    · rw [he] at hb hsb
      exact ⟨hb, hsb⟩
    · exact absurd hno hsome
    · exact absurd hno hsome

def Rejected (headerRoot : HeaderAnchored) (n : NodeForkChoice β σ) : Prop :=
  ∀ h ∈ n.headers, h ≠ headerRoot → h.hash ∉ n.hashesRejected

theorem Rejected.mono {r : HeaderAnchored} {n n' : NodeForkChoice β σ} (h : Rejected r n) (hs : n'.headers ⊆ n.headers)
    (he : n'.hashesRejected = n.hashesRejected) : Rejected r n' := fun x hx hr => by
  rw [he]
  exact h x (hs hx) hr

theorem foldl_cutOff_hashesRejected : ∀ (roots : List HeaderAnchored) (c : NodeForkChoice β σ),
    (roots.foldl cutOff c).hashesRejected = c.hashesRejected
  | [], _ => rfl
  | R :: roots, c => foldl_cutOff_hashesRejected roots (c.cutOff R)

theorem reinstall_hashesRejected (c : NodeForkChoice β σ) (installAt : HeaderAnchored → σ) (x : HeaderAnchored) :
    (c.reinstallWhenForkBelowBase installAt x).hashesRejected = c.hashesRejected := by
  unfold reinstallWhenForkBelowBase
  split
  · rfl
  · split <;> rfl

theorem loop_hashesRejected (accept : σ → HeaderAnchored → β → Except String σ) (installAt : HeaderAnchored → σ) :
    ∀ (fuel : Nat) (c : NodeForkChoice β σ), (updateTip.loop accept installAt fuel c).hashesRejected = c.hashesRejected
  | 0, c => by rw [loop_zero]; exact foldl_cutOff_hashesRejected _ c
  | fuel + 1, c => by
    have hX : ∀ (o : Option HeaderAnchored) (X : NodeForkChoice β σ), X.hashesRejected = c.hashesRejected →
        (updateTip.loop accept installAt fuel (match o with
          | some header => X.cutOff header
          | none => X)).hashesRejected = c.hashesRejected := by
      intro o X hX
      rw [loop_hashesRejected accept installAt fuel]
      cases o <;> exact hX
    rw [loop_succ]
    split
    · exact foldl_cutOff_hashesRejected _ c
    · split
      · exact foldl_cutOff_hashesRejected _ c
      · split
        exact hX _ _ (reinstall_hashesRejected c installAt _)

theorem updateTip_hashesRejected (c : NodeForkChoice β σ) (accept : σ → HeaderAnchored → β → Except String σ)
    (installAt : HeaderAnchored → σ) : (c.updateTip accept installAt).hashesRejected = c.hashesRejected := by
  show ((updateTip.loop accept installAt _ c).advanceBase accept).hashesRejected = c.hashesRejected
  obtain ⟨_, _, h⟩ := advanceBase_eq (updateTip.loop accept installAt ((c.headers.length + 1) * (c.headers.length + 1)) c) accept
  rw [h]
  exact loop_hashesRejected accept installAt _ c

structure Inv (headerRoot : HeaderAnchored) (sha256 : ByteArray → ByteArray) (iDToken : ByteArray)
    (accept : σ → HeaderAnchored → β → Except String σ) (installAt : HeaderAnchored → σ)
    (stack : List (ByteArray × List TXOutputTokenAnchor)) (lengthMax : Nat) (n : NodeForkChoice β σ) : Prop where
  tree : Tree headerRoot n
  anchoring : Anchoring headerRoot sha256 iDToken stack lengthMax n
  validated : Validated n accept
  longest : Longest n installAt
  known : Known n
  rejected : Rejected headerRoot n

theorem inv_updateTip {r : HeaderAnchored} {sha256 : ByteArray → ByteArray} {iDToken : ByteArray}
    {accept : σ → HeaderAnchored → β → Except String σ} {installAt : HeaderAnchored → σ}
    {stack : List (ByteArray × List TXOutputTokenAnchor)} {m : Nat} {c : NodeForkChoice β σ} (hRoot : r.hashPrevious = none)
    (ht : Tree r c) (ha : Anchoring r sha256 iDToken stack m c) (hv : Validated c accept) (hk : Known c)
    (hr : Rejected r c) :
    Inv r sha256 iDToken accept installAt stack m (c.updateTip accept installAt) := by
  have ⟨hs, ha', hv', hl', hk'⟩ := updateTip_spec (accept := accept) (installAt := installAt) hRoot ht ha hv hk
  exact ⟨hs.tree ht, ha', hv', hl', hk', hr.mono hs.sub.subset (updateTip_hashesRejected c accept installAt)⟩

theorem inv_blockBToken {r : HeaderAnchored} {sha256 : ByteArray → ByteArray} {iDToken : ByteArray}
    {accept : σ → HeaderAnchored → β → Except String σ} {installAt : HeaderAnchored → σ}
    {stack : List (ByteArray × List TXOutputTokenAnchor)} {m : Nat} {n : NodeForkChoice β σ}
    (hRoot : r.hashPrevious = none) (hi : Inv r sha256 iDToken accept installAt stack m n) (hash : ByteArray) (block : β) :
    Inv r sha256 iDToken accept installAt stack m (n.handle sha256 iDToken accept installAt (.blockBToken hash block)) := by
  cases hf : n.findHeader hash with
  | none => simp only [handle, hf]; exact hi
  | some hdr =>
  cases hb : n.blocks.any fun (entry : ByteArray × β) => bytesEqual entry.1 hash with
  | true => simp only [handle, hf, hb]; exact hi
  | false =>
    simp only [handle, hf, hb]
    let c : NodeForkChoice β σ := { n with blocks := n.blocks ++ [(hash, block)] }
    have ht : Tree r c := hi.tree.of_headers rfl
    have ha : Anchoring r sha256 iDToken stack m c := hi.anchoring.of_headers rfl rfl
    have hk : Known c := by
      intro e he
      rcases List.mem_append.mp he with he | he
      · exact hi.known e he
      · simp at he
        subst he
        exact ⟨hdr, (findHeader_some hf).1, (findHeader_some hf).2⟩
    have ⟨htip, A, path, s, hl, hacc⟩ := hi.validated
    refine inv_updateTip (c := c) hRoot ht ha ⟨htip, A, path, s, by rw [lineage_headers (n := n) (n' := c) rfl]; exact hl, ?_⟩ hk hi.rejected
    refine Accepts.mono (n := n) (fun x b hb => ?_) hacc
    unfold findBlock at hb ⊢
    show ((n.blocks ++ [(hash, block)]).find? fun (entry : ByteArray × β) => bytesEqual entry.1 x.hash).map Prod.snd = some b
    rw [List.find?_append]
    cases hf : n.blocks.find? (fun (entry : ByteArray × β) => bytesEqual entry.1 x.hash) with
    | none => rw [hf] at hb; cases hb
    | some e => rw [hf] at hb; simpa using hb

theorem Anchoring.push {r : HeaderAnchored} {sha256 : ByteArray → ByteArray} {iDToken : ByteArray}
    {stack : List (ByteArray × List TXOutputTokenAnchor)} {m : Nat} {n : NodeForkChoice β σ}
    (ha : Anchoring r sha256 iDToken stack m n) {hash : ByteArray} {anchors : List TXOutputTokenAnchor}
    (hfresh : ∀ entry ∈ stack, entry.1 ≠ hash) (hroot : hash ≠ r.hashBlockBitcoin) :
    Anchoring r sha256 iDToken (stack ++ [(hash, anchors)]) (max m (stack ++ [(hash, anchors)]).length) n where
  distinct := by
    rw [List.map_append, List.nodup_append]
    refine ⟨ha.distinct, by simp, ?_⟩
    intro a ha' b hb
    simp only [List.map_cons, List.map_nil, List.mem_singleton] at hb
    subst hb
    have ⟨e, he, hea⟩ := List.mem_map.mp ha'
    rw [← hea]
    exact hfresh e he
  rootOff := by
    intro entry he
    rcases List.mem_append.mp he with he | he
    · exact ha.rootOff entry he
    · simp at he
      rw [he]
      exact hroot
  anchored := fun h hh hr => by
    have ⟨entry, he, h1, h2⟩ := ha.anchored h hh hr
    exact ⟨entry, List.mem_append_left _ he, h1, h2⟩
  ordered := fun h hh p hp he hr => by
    have ⟨i, j, hi, hj, hij⟩ := ha.ordered h hh p hp he hr
    exact ⟨i, j, hi.append, hj.append, hij⟩
  deep := by
    rcases ha.deep with h | ⟨i, hi, hm⟩
    · exact Or.inl h
    · exact Or.inr ⟨i, hi.append, by omega⟩
  lengthLe := by omega

theorem insert_spec {r : HeaderAnchored} {sha256 : ByteArray → ByteArray} {iDToken : ByteArray}
    {accept : σ → HeaderAnchored → β → Except String σ} {stack : List (ByteArray × List TXOutputTokenAnchor)} {m : Nat}
    {n : NodeForkChoice β σ} (ht : Tree r n) (ha : Anchoring r sha256 iDToken stack m n) (hv : Validated n accept)
    {hash : ByteArray} {anchors : List TXOutputTokenAnchor}
    (hfresh : ∀ entry ∈ stack, entry.1 ≠ hash) (hroot : hash ≠ r.hashBlockBitcoin)
    {a : TXOutputTokenAnchor} (hwin : a ∈ drawAnchorsWinner sha256 hash anchors) (hid : a.iDToken = iDToken) :
    Tree r (n.insertHeaderPlaceholder hash a) ∧
      Anchoring r sha256 iDToken (stack ++ [(hash, anchors)]) (max m (stack ++ [(hash, anchors)]).length)
        (n.insertHeaderPlaceholder hash a) ∧
      Validated (n.insertHeaderPlaceholder hash a) accept ∧ (n.insertHeaderPlaceholder hash a).tip = n.tip ∧
      (n.insertHeaderPlaceholder hash a).base = n.base ∧ (n.insertHeaderPlaceholder hash a).stateBase = n.stateBase ∧
      (n.insertHeaderPlaceholder hash a).blocks = n.blocks ∧ Shrinks (n.insertHeaderPlaceholder hash a) n ∧
      (∀ x ∈ (n.insertHeaderPlaceholder hash a).headers, x ∉ n.headers → ∀ h ∈ n.headers, h.hash ≠ x.hash) := by
  have hpush := ha.push (anchors := anchors) hfresh hroot
  have hsame : Tree r n ∧ Anchoring r sha256 iDToken (stack ++ [(hash, anchors)]) (max m (stack ++ [(hash, anchors)]).length) n ∧
      Validated n accept ∧ n.tip = n.tip ∧ n.base = n.base ∧ n.stateBase = n.stateBase ∧ n.blocks = n.blocks ∧
      Shrinks n n ∧ (∀ x ∈ n.headers, x ∉ n.headers → ∀ h ∈ n.headers, h.hash ≠ x.hash) :=
    ⟨ht, hpush, hv, rfl, rfl, rfl, rfl, Shrinks.refl n, fun _ hx hn => absurd hx hn⟩
  unfold insertHeaderPlaceholder
  split
  · exact hsame
  cases hf1 : n.findHeader a.hashBlockReferenced with
  | some _ => exact hsame
  | none =>
    cases hf2 : n.findHeader a.hashBlockPreviousReferenced with
    | none => exact hsame
    | some prev =>
      simp only
      split
      · rename_i hge
        let P : HeaderAnchored :=
          { hash := a.hashBlockReferenced, hashPrevious := some a.hashBlockPreviousReferenced,
            height := prev.height + 1, hashBlockBitcoin := hash }
        let c : NodeForkChoice β σ := { n with headers := n.headers ++ [P] }
        show Tree r c ∧ Anchoring r sha256 iDToken (stack ++ [(hash, anchors)]) (max m (stack ++ [(hash, anchors)]).length) c ∧
          Validated c accept ∧ c.tip = n.tip ∧ c.base = n.base ∧ c.stateBase = n.stateBase ∧ c.blocks = n.blocks ∧
          Shrinks c n ∧ (∀ x ∈ c.headers, x ∉ n.headers → ∀ h ∈ n.headers, h.hash ≠ x.hash)
        have hP : ∀ h ∈ n.headers, h.hash ≠ P.hash := findHeader_none hf1
        have ⟨hprev, hprevh⟩ := findHeader_some hf2
        have hmem : ∀ x, x ∈ c.headers ↔ x ∈ n.headers ∨ x = P := fun x => by
          show x ∈ n.headers ++ [P] ↔ _
          simp
        have ht' : Tree r c := by
          refine ⟨?_, ?_, ?_, ?_⟩
          · show ((n.headers ++ [P]).map HeaderAnchored.hash).Nodup
            rw [List.map_append, List.nodup_append]
            refine ⟨ht.unique, by simp, ?_⟩
            intro x hx y hy
            simp only [List.map_cons, List.map_nil, List.mem_singleton] at hy
            subst hy
            have ⟨e, he, hex⟩ := List.mem_map.mp hx
            rw [← hex]
            exact hP e he
          · intro h hh he
            rcases (hmem h).mp hh with hh | rfl
            · exact ht.rootOnly h hh he
            · cases he
          · intro h hh z hz
            rcases (hmem h).mp hh with hh | rfl
            · have ⟨p, hp, h1, h2⟩ := ht.linked h hh z hz
              exact ⟨p, (hmem p).mpr (Or.inl hp), h1, h2⟩
            · simp only [P, Option.some.injEq] at hz
              exact ⟨prev, (hmem prev).mpr (Or.inl hprev), hprevh.trans hz, rfl⟩
          · intro h hh
            rcases (hmem h).mp hh with hh | rfl
            · exact ht.aboveRoot h hh
            · have := ht.aboveRoot prev hprev
              show r.height ≤ prev.height + 1
              omega
        have hnoP : ∀ x ∈ n.headers, ∀ p, x.hashPrevious = some p.hash → p ≠ P := by
          intro x hx p he hp
          subst hp
          have ⟨q, hq, hqh, _⟩ := ht.linked x hx _ he
          exact hP q hq hqh
        have hsh : Shrinks c n := by
          refine ⟨List.sublist_append_left _ _, ?_, fun _ _ => rfl⟩
          intro x hx p hp he
          rcases (hmem p).mp hp with hp | rfl
          · exact hp
          · exact absurd rfl (hnoP x hx _ he)
        have ⟨htip, A, path, s, hl, hacc⟩ := hv
        have hv' : Validated c accept := by
          refine ⟨(hmem _).mpr (Or.inl htip), A, path, s, ?_, Accepts.congr (n := n) (fun _ _ => rfl) hacc⟩
          rw [← hsh.lineage ht' n.tip htip]
          exact hl
        have hc : ∀ x ∈ c.headers, x ≠ P → x ∈ n.headers := fun x hx hne =>
          ((hmem x).mp hx).resolve_right hne
        refine ⟨ht', ?_, hv', rfl, rfl, rfl, rfl, hsh, fun x hx hn => ?_⟩
        rotate_left
        · rcases (hmem x).mp hx with hx' | hx'
          · exact absurd hx' hn
          · rw [hx']
            exact hP
        refine ⟨hpush.distinct, hpush.rootOff, ?_, ?_, hpush.deep, hpush.lengthLe⟩
        · intro h hh hr
          rcases (hmem h).mp hh with hh | rfl
          · exact hpush.anchored h hh hr
          · exact ⟨(hash, anchors), List.mem_append_right _ (by simp), rfl, a, hwin, hid, rfl⟩
        · intro h hh p hp he hr
          rcases (hmem h).mp hh with hh | rfl
          · rcases (hmem p).mp hp with hp | rfl
            · exact hpush.ordered h hh p hp he hr
            · exact absurd rfl (hnoP h hh _ he)
          · rcases (hmem p).mp hp with hpn | rfl
            · simp only [P, Option.some.injEq] at he
              have hpe : p = prev := eq_of_hash_eq ht.unique hpn hprev (he.symm.trans hprevh.symm)
              have ⟨j, hj⟩ := ha.index hpn hr
              rw [hpe] at hj
              rw [hpe]
              exact ⟨stack.length, j, indexOf_top stack (hash, anchors), hj.append, hj.lt⟩
            · simp only [P, Option.some.injEq] at he
              exact absurd (hprevh.trans he) (hP prev hprev)
      · exact hsame

theorem inserted_spec {r : HeaderAnchored} {sha256 : ByteArray → ByteArray} {iDToken : ByteArray}
    {accept : σ → HeaderAnchored → β → Except String σ} {stack : List (ByteArray × List TXOutputTokenAnchor)} {m : Nat}
    {n : NodeForkChoice β σ} (ht : Tree r n) (ha : Anchoring r sha256 iDToken stack m n) (hv : Validated n accept)
    {hash : ByteArray} {anchors : List TXOutputTokenAnchor}
    (hfresh : ∀ entry ∈ stack, entry.1 ≠ hash) (hroot : hash ≠ r.hashBlockBitcoin) :
    ∀ (winners : List TXOutputTokenAnchor), winners.length ≤ 1 →
      (∀ a ∈ winners, a ∈ drawAnchorsWinner sha256 hash anchors ∧ a.iDToken = iDToken) →
      Tree r (winners.foldl (fun (current : NodeForkChoice β σ) (anchor : TXOutputTokenAnchor) => current.insertHeaderPlaceholder hash anchor) n) ∧
      Anchoring r sha256 iDToken (stack ++ [(hash, anchors)]) (max m (stack ++ [(hash, anchors)]).length)
        (winners.foldl (fun (current : NodeForkChoice β σ) (anchor : TXOutputTokenAnchor) => current.insertHeaderPlaceholder hash anchor) n) ∧
      Validated (winners.foldl (fun (current : NodeForkChoice β σ) (anchor : TXOutputTokenAnchor) => current.insertHeaderPlaceholder hash anchor) n) accept ∧
      (winners.foldl (fun (current : NodeForkChoice β σ) (anchor : TXOutputTokenAnchor) => current.insertHeaderPlaceholder hash anchor) n).tip = n.tip ∧
      (winners.foldl (fun (current : NodeForkChoice β σ) (anchor : TXOutputTokenAnchor) => current.insertHeaderPlaceholder hash anchor) n).base = n.base ∧
      (winners.foldl (fun (current : NodeForkChoice β σ) (anchor : TXOutputTokenAnchor) => current.insertHeaderPlaceholder hash anchor) n).stateBase = n.stateBase ∧
      (winners.foldl (fun (current : NodeForkChoice β σ) (anchor : TXOutputTokenAnchor) => current.insertHeaderPlaceholder hash anchor) n).blocks = n.blocks ∧
      Shrinks (winners.foldl (fun (current : NodeForkChoice β σ) (anchor : TXOutputTokenAnchor) => current.insertHeaderPlaceholder hash anchor) n) n ∧
      (∀ x ∈ (winners.foldl (fun (current : NodeForkChoice β σ) (anchor : TXOutputTokenAnchor) => current.insertHeaderPlaceholder hash anchor) n).headers,
        x ∉ n.headers → ∀ h ∈ n.headers, h.hash ≠ x.hash)
  | [], _, _ => ⟨ht, ha.push hfresh hroot, hv, rfl, rfl, rfl, rfl, Shrinks.refl n, fun _ hx hn => absurd hx hn⟩
  | [a], _, hw => insert_spec (accept := accept) ht ha hv hfresh hroot (hw a (by simp)).1 (hw a (by simp)).2
  | _ :: _ :: _, hl, _ => by simp at hl

def preferenceResync (c : NodeForkChoice β σ) (header : HeaderAnchored) : Bool :=
  c.isAncestorOfTip header || (c.getAncestors header).any fun (ancestor : HeaderAnchored) => bytesEqual ancestor.hash c.tip.hash

theorem resync_eq (c : NodeForkChoice β σ) (installAt : HeaderAnchored → σ) :
    c.resyncWhenBehindWindowStored installAt =
      match findTallest c.headers c.preferenceResync with
      | some tallest =>
        if c.tip.height + COUNT_MAX_BLOCKS_STORED < tallest.height then
          match (c.getAncestors tallest).find? fun (ancestor : HeaderAnchored) => ancestor.height == tallest.height - COUNT_MAX_BLOCKS_STORED with
          | some baseNew => { c with blocks := [], base := baseNew, stateBase := installAt baseNew, tip := baseNew }
          | none => c
        else c
      | none => c := rfl

theorem resync_cases {r : HeaderAnchored} {c : NodeForkChoice β σ} (installAt : HeaderAnchored → σ) (ht : Tree r c)
    (htip : c.tip ∈ c.headers) :
    (∃ tallest baseNew, findTallest c.headers c.preferenceResync = some tallest ∧
      c.tip.height + COUNT_MAX_BLOCKS_STORED < tallest.height ∧ baseNew ∈ c.lineage tallest ∧
      baseNew.height = tallest.height - COUNT_MAX_BLOCKS_STORED ∧ baseNew ∈ c.getAncestors tallest ∧
      c.resyncWhenBehindWindowStored installAt =
        { c with blocks := [], base := baseNew, stateBase := installAt baseNew, tip := baseNew }) ∨
    ((¬∃ tallest, findTallest c.headers c.preferenceResync = some tallest ∧
      c.tip.height + COUNT_MAX_BLOCKS_STORED < tallest.height) ∧ c.resyncWhenBehindWindowStored installAt = c) := by
  cases hT : findTallest c.headers c.preferenceResync with
  | none =>
    right
    refine ⟨fun ⟨T, hT', _⟩ => ?_, ?_⟩
    · cases hT'
    · rw [resync_eq, hT]
  | some T =>
    by_cases hgt : c.tip.height + COUNT_MAX_BLOCKS_STORED < T.height
    · have hTm := (findTallest_some hT).1
      cases hf : (c.getAncestors T).find? fun (ancestor : HeaderAnchored) => ancestor.height == T.height - COUNT_MAX_BLOCKS_STORED with
      | none =>
        exfalso
        rw [List.find?_eq_none, getAncestors_eq ht hTm] at hf
        have ⟨y, hy, hyh⟩ := lineage_heights ht T hTm (T.height - COUNT_MAX_BLOCKS_STORED)
          (by have := ht.aboveRoot _ htip; omega) (by omega)
        exact hf y hy (by simp [hyh])
      | some baseNew =>
        left
        have hmem := List.mem_of_find?_eq_some hf
        have hh := List.find?_some hf
        simp only [beq_iff_eq] at hh
        refine ⟨T, baseNew, rfl, hgt, ?_, hh, hmem, ?_⟩
        · rw [getAncestors_eq ht hTm] at hmem
          exact hmem
        · rw [resync_eq, hT]
          simp only [hgt, ↓reduceIte, hf]
    · right
      refine ⟨fun ⟨T', hT', hgt'⟩ => ?_, ?_⟩
      · cases hT'
        exact hgt hgt'
      · rw [resync_eq, hT]
        simp only [hgt, ↓reduceIte]

theorem resync_spec {r : HeaderAnchored} {sha256 : ByteArray → ByteArray} {iDToken : ByteArray}
    {accept : σ → HeaderAnchored → β → Except String σ} {stack : List (ByteArray × List TXOutputTokenAnchor)} {m : Nat}
    {c : NodeForkChoice β σ} (installAt : HeaderAnchored → σ) (hRoot : r.hashPrevious = none) (ht : Tree r c)
    (ha : Anchoring r sha256 iDToken stack m c) (hv : Validated c accept) :
    Tree r (c.resyncWhenBehindWindowStored installAt) ∧
      Anchoring r sha256 iDToken stack m (c.resyncWhenBehindWindowStored installAt) ∧
      Validated (c.resyncWhenBehindWindowStored installAt) accept := by
  rcases resync_cases installAt ht hv.1 with ⟨T, baseNew, hT, hgt, hbl, hbh, _, he⟩ | ⟨_, he⟩
  · rw [he]
    have hTm := (findTallest_some hT).1
    have hbm : baseNew ∈ c.headers := lineage_sub c T hTm baseNew hbl
    refine ⟨ht.of_headers rfl, ⟨ha.distinct, ha.rootOff, ha.anchored, ha.ordered, ?_, ha.lengthLe⟩, ?_⟩
    · right
      have hroot := ht.aboveRoot _ hv.1
      have hbr : baseNew ≠ r := by
        intro hb
        subst hb
        omega
      have ⟨i, j, hi, hj, hle⟩ := lineage_index hRoot ht ha T hTm baseNew hbl hbr
      have := hi.lt
      have := ha.lengthLe
      have hc : COUNT_MAX_BLOCKS_STORED = 2054 := rfl
      exact ⟨j, hj, by omega⟩
    · have ⟨A, hA⟩ := lineage_last c baseNew
      have hl2 := lineage_headers (n := c)
        (n' := ({ c with blocks := [], base := baseNew, stateBase := installAt baseNew, tip := baseNew } : NodeForkChoice β σ))
        rfl baseNew
      exact ⟨hbm, A, [], installAt baseNew, hl2.trans hA, rfl⟩
  · rw [he]
    exact ⟨ht, ha, hv⟩

theorem insert_sub (n : NodeForkChoice β σ) (hash : ByteArray) (a : TXOutputTokenAnchor) :
    n.headers ⊆ (n.insertHeaderPlaceholder hash a).headers ∧ (n.insertHeaderPlaceholder hash a).blocks = n.blocks := by
  unfold insertHeaderPlaceholder
  split
  · exact ⟨fun _ hx => hx, rfl⟩
  split
  · split
    · exact ⟨fun x hx => List.mem_append_left _ hx, rfl⟩
    · exact ⟨fun _ hx => hx, rfl⟩
  · exact ⟨fun _ hx => hx, rfl⟩

theorem inserted_known {hash : ByteArray} : ∀ (winners : List TXOutputTokenAnchor) (n : NodeForkChoice β σ), Known n →
    Known (winners.foldl (fun (current : NodeForkChoice β σ) (anchor : TXOutputTokenAnchor) => current.insertHeaderPlaceholder hash anchor) n)
  | [], _, hk => hk
  | a :: winners, n, hk => by
    refine inserted_known winners (n.insertHeaderPlaceholder hash a) fun e he => ?_
    have ⟨hs, hb⟩ := insert_sub n hash a
    rw [hb] at he
    have ⟨h, hh, hhe⟩ := hk e he
    exact ⟨h, hs hh, hhe⟩

theorem insert_rejected {r : HeaderAnchored} (n : NodeForkChoice β σ) (hash : ByteArray) (a : TXOutputTokenAnchor)
    (h : Rejected r n) : Rejected r (n.insertHeaderPlaceholder hash a) := by
  unfold insertHeaderPlaceholder
  split
  · exact h
  · rename_i hrej
    split
    · split
      · intro x hx hr
        rcases List.mem_append.mp hx with hx | hx
        · exact h x hx hr
        · simp only [List.mem_singleton] at hx
          rw [hx]
          intro hm
          exact hrej (List.any_eq_true.mpr ⟨_, hm, by simp [bytesEqual_eq]⟩)
      · exact h
    · exact h

theorem inserted_rejected {r : HeaderAnchored} {hash : ByteArray} : ∀ (winners : List TXOutputTokenAnchor) (n : NodeForkChoice β σ),
    Rejected r n → Rejected r (winners.foldl (fun (current : NodeForkChoice β σ) (anchor : TXOutputTokenAnchor) =>
      current.insertHeaderPlaceholder hash anchor) n)
  | [], _, h => h
  | a :: winners, n, h => inserted_rejected winners (n.insertHeaderPlaceholder hash a) (insert_rejected n hash a h)

theorem inv_blockBitcoin {r : HeaderAnchored} {sha256 : ByteArray → ByteArray} {iDToken : ByteArray}
    {accept : σ → HeaderAnchored → β → Except String σ} {installAt : HeaderAnchored → σ}
    {stack : List (ByteArray × List TXOutputTokenAnchor)} {m : Nat} {n : NodeForkChoice β σ}
    (hRoot : r.hashPrevious = none) (hi : Inv r sha256 iDToken accept installAt stack m n) (hash : ByteArray)
    (anchors : List TXOutputTokenAnchor) (hfresh : ∀ entry ∈ stack, entry.1 ≠ hash) (hroot : hash ≠ r.hashBlockBitcoin) :
    Inv r sha256 iDToken accept installAt (stack ++ [(hash, anchors)]) (max m (stack ++ [(hash, anchors)]).length)
      (n.handle sha256 iDToken accept installAt (.blockBitcoin hash anchors)) := by
  have ⟨h1, h2, h3, _, _, _⟩ := inserted_spec (accept := accept) (anchors := anchors) hi.tree hi.anchoring hi.validated hfresh hroot
    ((drawAnchorsWinner sha256 hash anchors).filter fun (anchor : TXOutputTokenAnchor) => bytesEqual anchor.iDToken iDToken)
    (winners_le_one sha256 hash anchors iDToken)
    (fun a ha => by
      simp only [List.mem_filter, bytesEqual_eq, decide_eq_true_eq] at ha
      exact ha)
  have ⟨g1, g2, g3⟩ := resync_spec (accept := accept) installAt hRoot h1 h2 h3
  have hk1 := inserted_known (hash := hash)
    ((drawAnchorsWinner sha256 hash anchors).filter fun (anchor : TXOutputTokenAnchor) => bytesEqual anchor.iDToken iDToken)
    n hi.known
  have hk2 : Known ((((drawAnchorsWinner sha256 hash anchors).filter fun (anchor : TXOutputTokenAnchor) =>
      bytesEqual anchor.iDToken iDToken).foldl (fun (current : NodeForkChoice β σ) (anchor : TXOutputTokenAnchor) =>
        current.insertHeaderPlaceholder hash anchor) n).resyncWhenBehindWindowStored installAt) := by
    rcases resync_cases installAt h1 h3.1 with ⟨_, _, _, _, _, _, _, he⟩ | ⟨_, he⟩
    · rw [he]
      intro e he'
      simp at he'
    · rw [he]
      exact hk1
  have hr1 := inserted_rejected (r := r) (hash := hash)
    ((drawAnchorsWinner sha256 hash anchors).filter fun (anchor : TXOutputTokenAnchor) => bytesEqual anchor.iDToken iDToken)
    n hi.rejected
  have hr2 : Rejected r ((((drawAnchorsWinner sha256 hash anchors).filter fun (anchor : TXOutputTokenAnchor) =>
      bytesEqual anchor.iDToken iDToken).foldl (fun (current : NodeForkChoice β σ) (anchor : TXOutputTokenAnchor) =>
        current.insertHeaderPlaceholder hash anchor) n).resyncWhenBehindWindowStored installAt) := by
    rcases resync_cases installAt h1 h3.1 with ⟨_, _, _, _, _, _, _, he⟩ | ⟨_, he⟩
    · rw [he]
      exact hr1
    · rw [he]
      exact hr1
  exact inv_updateTip hRoot g1 g2 g3 hk2 hr2

def rollStep (current : NodeForkChoice β σ) (header : HeaderAnchored) : NodeForkChoice β σ :=
  let current :=
    if current.isAncestorOfTip header then
      match current.findPrevious header with
      | some previous => { current with tip := previous }
      | none => current
    else
      current
  current.cutOff header

theorem cut_spec {r : HeaderAnchored} {sha256 : ByteArray → ByteArray} {iDToken : ByteArray}
    {accept : σ → HeaderAnchored → β → Except String σ} {stack : List (ByteArray × List TXOutputTokenAnchor)} {m : Nat}
    {c : NodeForkChoice β σ} (ht : Tree r c) (ha : Anchoring r sha256 iDToken stack m c) (hv : Validated c accept)
    (H : HeaderAnchored) (hkeep : ∀ a ∈ c.lineage c.tip, a.hash ≠ H.hash) :
    Tree r (c.cutOff H) ∧ Anchoring r sha256 iDToken stack m (c.cutOff H) ∧ Validated (c.cutOff H) accept ∧
      (c.cutOff H).headers.Sublist c.headers ∧ (c.cutOff H).base = c.base ∧ (c.cutOff H).stateBase = c.stateBase ∧
      ∀ x ∈ (c.cutOff H).headers, x.hash ≠ H.hash := by
  have hs := shrinks_cutOff ht H
  have hk := cutOff_keeps ht H hv.1 hkeep
  exact ⟨hs.tree ht, ha.shrink hs.sub.subset rfl, hs.validated ht hv rfl rfl rfl hk, hs.sub, rfl, rfl,
    (cutOff_spec ht H).2.2.2⟩

theorem rollStep_spec {r : HeaderAnchored} {sha256 : ByteArray → ByteArray} {iDToken : ByteArray}
    {accept : σ → HeaderAnchored → β → Except String σ} {ys : List (ByteArray × List TXOutputTokenAnchor)}
    {hash : ByteArray} {anchors : List TXOutputTokenAnchor} {m : Nat} {n0 c : NodeForkChoice β σ}
    (hRoot : r.hashPrevious = none) (hu0 : (n0.headers.map HeaderAnchored.hash).Nodup) (hm : m ≤ ys.length + 6)
    (ht : Tree r c) (ha : Anchoring r sha256 iDToken (ys ++ [(hash, anchors)]) m c) (hv : Validated c accept)
    (hsub : c.headers.Sublist n0.headers) {H : HeaderAnchored} (hH : H ∈ n0.headers) (hHb : H.hashBlockBitcoin = hash) :
    Tree r (rollStep c H) ∧ Anchoring r sha256 iDToken (ys ++ [(hash, anchors)]) m (rollStep c H) ∧
      Validated (rollStep c H) accept ∧ (rollStep c H).headers.Sublist c.headers ∧ (rollStep c H).base = c.base ∧
      (rollStep c H).stateBase = c.stateBase ∧ ∀ x ∈ (rollStep c H).headers, x.hash ≠ H.hash := by
  have hHr : H ≠ r := by
    intro he
    subst he
    exact ha.rootOff (hash, anchors) (List.mem_append_right _ (by simp)) hHb.symm
  have htop := indexOf_top ys (hash, anchors)
  unfold rollStep
  by_cases hanc : c.isAncestorOfTip H = true
  · simp only [hanc, ↓reduceIte]
    have ⟨a, haL, hah⟩ := (isAncestorOfTip_iff ht hv.1 H).mp hanc
    have ham : a ∈ c.headers := lineage_sub c c.tip hv.1 a haL
    have hae : a = H := eq_of_hash_eq hu0 (hsub.subset ham) hH hah
    subst hae
    have hat : a = c.tip := by
      refine Classical.byContradiction fun hne => ?_
      have ⟨i, j, hi, hj, hle⟩ := lineage_index hRoot ht ha c.tip hv.1 a haL hHr
      have hlt := (lineage_height c c.tip a haL).2 hne
      rw [hHb] at hj
      have := hj.unique ha.distinct htop
      have := hi.lt
      simp at this
      omega
    have htr : c.tip ≠ r := hat ▸ hHr
    have ⟨p, hpm, hp, hph, hlp⟩ := ht.parent hv.1 htr
    rw [← hat] at hp
    simp only [hp]
    let c1 : NodeForkChoice β σ := { c with tip := p }
    have ⟨_, A, path, s, hl, hacc⟩ := hv
    have hbt : c.base ≠ c.tip := by
      intro hbt
      rcases ha.deep with h | ⟨i, hi, him⟩
      · exact htr (hbt ▸ h)
      · rw [hbt, ← hat, hHb] at hi
        have := hi.unique ha.distinct htop
        omega
    have ⟨path', mid, hl', hacc'⟩ : ∃ path' mid, c.lineage p = A ++ c.base :: path' ∧ Accepts c accept c.stateBase path' mid := by
      rcases List.eq_nil_or_concat path with rfl | ⟨path', z, rfl⟩
      · rw [hlp] at hl
        have := (List.append_inj' (hl.trans (by simp : A ++ [c.base] = A ++ [c.base])) rfl).2
        simp at this
        exact absurd this.symm hbt
      · rw [List.concat_eq_append] at hl hacc
        have h2 : c.lineage p ++ [c.tip] = (A ++ c.base :: path') ++ [z] := by rw [← hlp, hl]; simp
        have ⟨mid, hmid, _⟩ := (Accepts.append (l1 := path') (l2 := [z])).mp hacc
        exact ⟨path', mid, (List.append_inj' h2 rfl).1, hmid⟩
    have ht1 : Tree r c1 := ht.of_headers rfl
    have ha1 : Anchoring r sha256 iDToken (ys ++ [(hash, anchors)]) m c1 := ha.of_headers rfl rfl
    have hlc : ∀ x, c1.lineage x = c.lineage x := lineage_headers (n := c) (n' := c1) rfl
    have hv1 : Validated c1 accept :=
      ⟨hpm, A, path', mid, by rw [hlc]; exact hl', Accepts.mono (n := c) (n' := c1) (fun _ _ h => h) hacc'⟩
    have hkeep : ∀ a' ∈ c1.lineage c1.tip, a'.hash ≠ a.hash := by
      intro a' ha' he
      rw [hlc] at ha'
      have ham' := lineage_sub c p hpm a' ha'
      have := eq_of_hash_eq ht.unique ham' ham he
      subst this
      have := (lineage_height c p _ ha').1
      rw [hat] at this
      omega
    exact cut_spec ht1 ha1 hv1 a hkeep
  · simp only [hanc]
    refine cut_spec ht ha hv H fun a haL hah => hanc ?_
    exact (isAncestorOfTip_iff ht hv.1 H).mpr ⟨a, haL, hah⟩

theorem rollFold_spec {r : HeaderAnchored} {sha256 : ByteArray → ByteArray} {iDToken : ByteArray}
    {accept : σ → HeaderAnchored → β → Except String σ} {ys : List (ByteArray × List TXOutputTokenAnchor)}
    {hash : ByteArray} {anchors : List TXOutputTokenAnchor} {m : Nat} {n0 : NodeForkChoice β σ}
    (hRoot : r.hashPrevious = none) (hu0 : (n0.headers.map HeaderAnchored.hash).Nodup) (hm : m ≤ ys.length + 6) :
    ∀ (Hs : List HeaderAnchored) (c : NodeForkChoice β σ), (∀ H ∈ Hs, H ∈ n0.headers ∧ H.hashBlockBitcoin = hash) →
      Tree r c → Anchoring r sha256 iDToken (ys ++ [(hash, anchors)]) m c → Validated c accept →
      c.headers.Sublist n0.headers →
      Tree r (Hs.foldl rollStep c) ∧ Anchoring r sha256 iDToken (ys ++ [(hash, anchors)]) m (Hs.foldl rollStep c) ∧
        Validated (Hs.foldl rollStep c) accept ∧ (Hs.foldl rollStep c).headers.Sublist c.headers ∧
        (Hs.foldl rollStep c).base = c.base ∧ (Hs.foldl rollStep c).stateBase = c.stateBase ∧
        ∀ H ∈ Hs, ∀ x ∈ (Hs.foldl rollStep c).headers, x.hash ≠ H.hash
  | [], c, _, ht, ha, hv, _ => ⟨ht, ha, hv, List.Sublist.refl _, rfl, rfl, by simp⟩
  | H :: Hs, c, hHs, ht, ha, hv, hsub => by
    have ⟨hH, hHb⟩ := hHs H (by simp)
    have ⟨t1, a1, v1, s1, b1, sb1, x1⟩ := rollStep_spec hRoot hu0 hm ht ha hv hsub hH hHb
    have ⟨t2, a2, v2, s2, b2, sb2, x2⟩ := rollFold_spec hRoot hu0 hm Hs (rollStep c H)
      (fun H' hH' => hHs H' (by simp [hH'])) t1 a1 v1 (s1.trans hsub)
    refine ⟨t2, a2, v2, s2.trans s1, b2.trans b1, sb2.trans sb1, ?_⟩
    intro H' hH' x hx
    rcases List.mem_cons.mp hH' with rfl | hH'
    · exact x1 x (s2.subset hx)
    · exact x2 H' hH' x hx

theorem Anchoring.pop {r : HeaderAnchored} {sha256 : ByteArray → ByteArray} {iDToken : ByteArray}
    {ys : List (ByteArray × List TXOutputTokenAnchor)} {hash : ByteArray} {anchors : List TXOutputTokenAnchor} {m : Nat}
    {c : NodeForkChoice β σ} (ha : Anchoring r sha256 iDToken (ys ++ [(hash, anchors)]) m c)
    (hoff : ∀ x ∈ c.headers, x.hashBlockBitcoin ≠ hash) (hbase : c.base ∈ c.headers) :
    Anchoring r sha256 iDToken ys m c where
  distinct := by
    have := ha.distinct
    rw [List.map_append, List.nodup_append] at this
    exact this.1
  rootOff := fun e he => ha.rootOff e (List.mem_append_left _ he)
  anchored := fun h hh hr => by
    have ⟨entry, he, h1, h2⟩ := ha.anchored h hh hr
    refine ⟨entry, ?_, h1, h2⟩
    rcases List.mem_append.mp he with he | he
    · exact he
    · simp at he
      subst he
      exact absurd h1.symm (hoff h hh)
  ordered := fun h hh p hp he hr => by
    have ⟨i, j, hi, hj, hij⟩ := ha.ordered h hh p hp he hr
    exact ⟨i, j, hi.of_append (hoff h hh), hj.of_append (hoff p hp), hij⟩
  deep := by
    rcases ha.deep with h | ⟨i, hi, hm⟩
    · exact Or.inl h
    · exact Or.inr ⟨i, hi.of_append (hoff _ hbase), hm⟩
  lengthLe := by
    have := ha.lengthLe
    simp at this
    omega

theorem rollFold_hashesRejected : ∀ (Hs : List HeaderAnchored) (c : NodeForkChoice β σ),
    (Hs.foldl rollStep c).hashesRejected = c.hashesRejected
  | [], _ => rfl
  | H :: Hs, c => by
    rw [List.foldl_cons, rollFold_hashesRejected Hs (rollStep c H)]
    unfold rollStep
    split
    · split <;> rfl
    · rfl

theorem inv_rollBack {r : HeaderAnchored} {sha256 : ByteArray → ByteArray} {iDToken : ByteArray}
    {accept : σ → HeaderAnchored → β → Except String σ} {installAt : HeaderAnchored → σ}
    {ys : List (ByteArray × List TXOutputTokenAnchor)} {hash : ByteArray} {anchors : List TXOutputTokenAnchor} {m : Nat}
    {n : NodeForkChoice β σ} (hRoot : r.hashPrevious = none)
    (hi : Inv r sha256 iDToken accept installAt (ys ++ [(hash, anchors)]) m n) (hm : m ≤ ys.length + 6) :
    Inv r sha256 iDToken accept installAt ys m (n.handle sha256 iDToken accept installAt (.rollBackBlockBitcoin hash)) := by
  have heq : n.handle sha256 iDToken accept installAt (.rollBackBlockBitcoin hash) =
      ((n.headers.filter fun (header : HeaderAnchored) => bytesEqual header.hashBlockBitcoin hash).foldl rollStep n).updateTip accept installAt :=
    rfl
  rw [heq]
  have hk : ∀ (Hs : List HeaderAnchored) (c : NodeForkChoice β σ), Known c → Known (Hs.foldl rollStep c) := by
    intro Hs
    induction Hs with
    | nil => intro c h; exact h
    | cons H Hs ih => intro c _; exact ih _ (known_cutOff _ H)
  have ⟨t, a, v, s, _, _, x⟩ := rollFold_spec (accept := accept) (anchors := anchors) hRoot hi.tree.unique hm
    (n.headers.filter fun (header : HeaderAnchored) => bytesEqual header.hashBlockBitcoin hash) n
    (fun H hH => by
      simp only [List.mem_filter, bytesEqual_eq, decide_eq_true_eq] at hH
      exact hH)
    hi.tree hi.anchoring hi.validated (List.Sublist.refl _)
  refine inv_updateTip hRoot t (a.pop ?_ v.base_mem) v (hk _ n hi.known) (hi.rejected.mono s.subset (rollFold_hashesRejected _ n))
  intro y hy hyb
  have hyn := s.subset hy
  exact x y (List.mem_filter.mpr ⟨hyn, by simp [bytesEqual_eq, hyb]⟩) y hy rfl

theorem mem_lineage_trans (n : NodeForkChoice β σ) {x y z : HeaderAnchored} (hy : y ∈ n.lineage x) (hz : z ∈ n.lineage y) :
    z ∈ n.lineage x := by
  obtain ⟨A, B, hAB⟩ := List.append_of_mem hy
  rw [lineage_prefix n x A y B hAB] at hz
  rw [hAB]
  rcases List.mem_append.mp hz with h | h
  · exact List.mem_append_left _ h
  · simp only [List.mem_singleton] at h
    rw [h]
    simp

theorem Validated.congr {n n' : NodeForkChoice β σ} {accept : σ → HeaderAnchored → β → Except String σ}
    (hv : Validated n accept) (hh : n'.headers = n.headers) (hbl : n'.blocks = n.blocks) (hbase : n'.base = n.base)
    (hsb : n'.stateBase = n.stateBase) (htip : n'.tip = n.tip) : Validated n' accept := by
  have ⟨htm, A, P, st, hl, hacc⟩ := hv
  refine ⟨by rw [htip, hh]; exact htm, A, P, st, by rw [htip, lineage_headers hh, hbase]; exact hl, ?_⟩
  rw [hsb]
  exact Accepts.congr (n := n) (fun y _ => by unfold findBlock; rw [hbl]) hacc

theorem validated_retip {n : NodeForkChoice β σ} {accept : σ → HeaderAnchored → β → Except String σ}
    (hv : Validated n accept) {x : HeaderAnchored} (hx : x ∈ n.lineage n.tip) (hb : n.base ∈ n.lineage x)
    (n' : NodeForkChoice β σ) (hh : n'.headers = n.headers) (hbl : n'.blocks = n.blocks) (hbase : n'.base = n.base)
    (hsb : n'.stateBase = n.stateBase) (htip : n'.tip = x) : Validated n' accept := by
  have ⟨htm, A0, P, _, hl, hacc⟩ := hv
  obtain ⟨X, Y, hXY⟩ := List.append_of_mem hx
  have hXx := lineage_prefix n n.tip X x Y hXY
  obtain ⟨U, V, hUV⟩ := List.append_of_mem hb
  have hl2 : n.lineage n.tip = U ++ n.base :: (V ++ Y) := by
    have : n.lineage n.tip = n.lineage x ++ Y := by rw [hXY, hXx]; simp
    rw [this, hUV]
    simp
  have hnd := lineage_nodup n n.tip
  rw [hl] at hnd
  have ⟨_, hP⟩ := nodup_split_unique hnd (hl.symm.trans hl2)
  rw [hP] at hacc
  have ⟨stateMid, h1, _⟩ := Accepts.append.mp hacc
  refine ⟨by rw [htip, hh]; exact lineage_sub n n.tip htm x hx, U, V, stateMid, ?_, ?_⟩
  · rw [htip, lineage_headers hh, hbase]
    exact hUV
  · rw [hsb]
    exact Accepts.congr (n := n) (fun y _ => by unfold findBlock; rw [hbl]) h1

theorem validated_at {n : NodeForkChoice β σ} {accept : σ → HeaderAnchored → β → Except String σ}
    (hm : n.tip ∈ n.headers) (hb : n.base = n.tip) : Validated n accept := by
  have ⟨A, hA⟩ := lineage_last n n.tip
  exact ⟨hm, A, [], n.stateBase, by rw [hA, hb], rfl⟩

theorem hash_ne_of_lower {r : HeaderAnchored} {n : NodeForkChoice β σ} (ht : Tree r n) {a H : HeaderAnchored}
    (ha : a ∈ n.headers) (hH : H ∈ n.headers) (hlt : a.height < H.height) : a.hash ≠ H.hash := by
  intro he
  rw [eq_of_hash_eq ht.unique ha hH he] at hlt
  exact Nat.lt_irrefl _ hlt

theorem backOff_cases (n : NodeForkChoice β σ) (installAt : HeaderAnchored → σ) (hash : ByteArray) :
    (n.backOffRejected installAt hash = { n with hashesRejected := n.hashesRejected ++ [hash] } ∧
      ∀ H, n.findHeader hash = some H → n.findPrevious H = none) ∨
    ∃ H p, n.findHeader hash = some H ∧ n.findPrevious H = some p ∧
      ((n.isAncestorOfTip H = false ∧
          n.backOffRejected installAt hash = ({ n with hashesRejected := n.hashesRejected ++ [hash] } : NodeForkChoice β σ).cutOff H) ∨
        (n.isAncestorOfTip H = true ∧ (∃ q qs, n.getPathFromBase H = some (q :: qs)) ∧
          n.backOffRejected installAt hash =
            ({ n with hashesRejected := n.hashesRejected ++ [hash], tip := p } : NodeForkChoice β σ).cutOff H) ∨
        (n.isAncestorOfTip H = true ∧ (∀ q qs, n.getPathFromBase H ≠ some (q :: qs)) ∧
          n.backOffRejected installAt hash =
            ({ n with hashesRejected := n.hashesRejected ++ [hash], base := p, stateBase := installAt p, tip := p } :
              NodeForkChoice β σ).cutOff H)) := by
  unfold backOffRejected
  cases hf : n.findHeader hash with
  | none => exact Or.inl ⟨rfl, fun _ h => by cases h⟩
  | some H =>
    dsimp only
    cases hp : n.findPrevious H with
    | none =>
      refine Or.inl ⟨rfl, fun H' h => ?_⟩
      cases h
      exact hp
    | some p =>
      dsimp only
      refine Or.inr ⟨H, p, rfl, hp, ?_⟩
      cases ha : n.isAncestorOfTip H with
      | false => exact Or.inl ⟨rfl, rfl⟩
      | true =>
        right
        cases hq : n.getPathFromBase H with
        | none => exact Or.inr ⟨rfl, (fun _ _ h => by cases h), rfl⟩
        | some path =>
          cases path with
          | nil => exact Or.inr ⟨rfl, (fun _ _ h => by cases h), rfl⟩
          | cons q qs => exact Or.inl ⟨rfl, ⟨q, qs, rfl⟩, rfl⟩

theorem backOff_spec {r : HeaderAnchored} {sha256 : ByteArray → ByteArray} {iDToken : ByteArray}
    {accept : σ → HeaderAnchored → β → Except String σ} {installAt : HeaderAnchored → σ}
    {stack : List (ByteArray × List TXOutputTokenAnchor)} {m : Nat} {n : NodeForkChoice β σ}
    (hRoot : r.hashPrevious = none) (hi : Inv r sha256 iDToken accept installAt stack m n) (hash : ByteArray) :
    Tree r (n.backOffRejected installAt hash) ∧ Anchoring r sha256 iDToken stack m (n.backOffRejected installAt hash) ∧
      Validated (n.backOffRejected installAt hash) accept ∧ Known (n.backOffRejected installAt hash) ∧
      Rejected r (n.backOffRejected installAt hash) ∧ (n.backOffRejected installAt hash).headers ⊆ n.headers ∧
      (∀ x ∈ n.headers, (∀ a ∈ n.lineage x, a.hash ≠ hash) → x ∈ (n.backOffRejected installAt hash).headers) := by
  have ht := hi.tree
  have hv := hi.validated
  have htip := hv.1
  rcases backOff_cases n installAt hash with ⟨he, hnone⟩ | ⟨H, p, hf, hp, hcase⟩
  · rw [he]
    refine ⟨ht.of_headers rfl, hi.anchoring.of_headers rfl rfl, hv.congr rfl rfl rfl rfl rfl,
      hi.known, fun x hx hr => ?_, fun _ hx => hx, fun _ hx _ => hx⟩
    show x.hash ∉ n.hashesRejected ++ [hash]
    rw [List.mem_append, not_or]
    refine ⟨hi.rejected x hx hr, fun hxh => ?_⟩
    simp only [List.mem_singleton] at hxh
    have hfx : n.findHeader hash = some x := by rw [← hxh]; exact findHeader_of_mem ht.unique hx
    have hpx := hnone x hfx
    cases hxp : x.hashPrevious with
    | none => exact hr (ht.rootOnly x hx hxp)
    | some z =>
      have ⟨q, hq, hqh, _⟩ := ht.linked x hx z hxp
      rw [findPrevious_of_mem ht.unique hq (by rw [hxp, hqh])] at hpx
      cases hpx
  · have ⟨hHm, hHh⟩ := findHeader_some hf
    have ⟨hpm, _⟩ := findPrevious_some hp
    have hph := ht.previous hHm hp
    have hHr : H ≠ r := by
      intro he
      rw [he] at hp
      simp [findPrevious, hRoot] at hp
    have ⟨_, _, _, _, hlH⟩ := ht.parent hHm hHr
    have hlHp : n.lineage H = n.lineage p ++ [H] := by
      rw [lineage_some hp (by omega)]
    have hpH : p ∈ n.lineage H := by rw [hlHp]; exact List.mem_append_left _ (mem_lineage_self n p)
    have hneP : ∀ a ∈ n.lineage p, a.hash ≠ H.hash := fun a ha =>
      hash_ne_of_lower ht (lineage_sub n p hpm a ha) hHm (by have := (lineage_height n p a ha).1; omega)
    have finish : ∀ d : NodeForkChoice β σ, Tree r d → Validated d accept → Anchoring r sha256 iDToken stack m d →
        d.headers = n.headers → d.blocks = n.blocks → d.hashesRejected = n.hashesRejected ++ [hash] →
        (∀ a ∈ n.lineage d.tip, a.hash ≠ H.hash) →
        Tree r (d.cutOff H) ∧ Anchoring r sha256 iDToken stack m (d.cutOff H) ∧ Validated (d.cutOff H) accept ∧
          Known (d.cutOff H) ∧ Rejected r (d.cutOff H) ∧ (d.cutOff H).headers ⊆ n.headers ∧
          (∀ x ∈ n.headers, (∀ a ∈ n.lineage x, a.hash ≠ hash) → x ∈ (d.cutOff H).headers) := by
      intro d htd hvd had hh _ hhr hne
      have ⟨hsub, _, _, hcut⟩ := cutOff_spec htd H
      refine ⟨(shrinks_cutOff htd H).tree htd, had.shrink hsub.subset rfl,
        (shrinks_cutOff htd H).validated htd hvd rfl rfl rfl (cutOff_keeps htd H hvd.1 fun a ha => hne a (by rw [← lineage_headers hh]; exact ha)), known_cutOff d H,
        fun x hx hr => ?_, fun x hx => hh ▸ hsub.subset hx, fun x hx hxl => ?_⟩
      · show x.hash ∉ d.hashesRejected
        rw [hhr, List.mem_append, not_or]
        refine ⟨hi.rejected x (hh ▸ hsub.subset hx) hr, fun hxh => ?_⟩
        simp only [List.mem_singleton] at hxh
        exact hcut x hx (hxh.trans hHh.symm)
      · refine cutOff_keeps htd H (hh ▸ hx) fun a ha => ?_
        rw [lineage_headers hh] at ha
        rw [hHh]
        exact hxl a ha
    rcases hcase with ⟨hanc, he⟩ | ⟨hanc, ⟨q, qs, hq⟩, he⟩ | ⟨hanc, hq, he⟩
    · rw [he]
      refine finish _ (ht.of_headers rfl) (hv.congr rfl rfl rfl rfl rfl)
        (hi.anchoring.of_headers rfl rfl) rfl rfl rfl fun a ha hah => ?_
      have := (isAncestorOfTip_iff ht htip H).mpr ⟨a, ha, hah⟩
      rw [hanc] at this
      cases this
    · rw [he]
      have ⟨a, ha, hah⟩ := (isAncestorOfTip_iff ht htip H).mp hanc
      have hHt : H ∈ n.lineage n.tip := by
        rw [eq_of_hash_eq ht.unique (lineage_sub n n.tip htip a ha) hHm hah] at ha
        exact ha
      have ⟨A, hA⟩ := lineage_of_getPathFromBase ht hHm hv.base_mem hq
      have hbH : n.base ∈ n.lineage H := by rw [hA]; simp
      have hbp : n.base ∈ n.lineage p := by
        rw [hlHp] at hbH
        rcases List.mem_append.mp hbH with h | h
        · exact h
        · simp only [List.mem_singleton] at h
          have hl' : n.lineage H = n.lineage p ++ n.base :: [] := by rw [hlHp, h]
          rw [getPathFromBase_of_lineage ht hHm hl'] at hq
          cases hq
      refine finish _ (ht.of_headers rfl)
        (validated_retip hv (mem_lineage_trans n hHt hpH) hbp _ rfl rfl rfl rfl rfl)
        (hi.anchoring.of_headers rfl rfl) rfl rfl rfl fun a ha => ?_
      exact hneP a ha
    · rw [he]
      have ⟨a, ha, hah⟩ := (isAncestorOfTip_iff ht htip H).mp hanc
      have hHt : H ∈ n.lineage n.tip := by
        rw [eq_of_hash_eq ht.unique (lineage_sub n n.tip htip a ha) hHm hah] at ha
        exact ha
      have ⟨_, A0, P, _, hl, _⟩ := hv
      have hHb : H ∈ n.lineage n.base := by
        have hbl := lineage_prefix n n.tip A0 n.base P hl
        rw [hl] at hHt
        rcases List.mem_append.mp hHt with h | h
        · rw [hbl]; exact List.mem_append_left _ h
        · rcases List.mem_cons.mp h with h | h
          · rw [hbl, h]; simp
          · exfalso
            have ⟨P1, _, _, _, hpath⟩ := getPathFromBase_of_mem_path ht htip hl h
            cases P1 with
            | nil => exact hq H [] hpath
            | cons q P1 => exact hq q (P1 ++ [H]) hpath
      have hpb : p ∈ n.lineage n.base := mem_lineage_trans n hHb hpH
      have hdeep : p = r ∨ ∃ i, IndexOf stack p.hashBlockBitcoin i ∧ i + 7 ≤ m := by
        by_cases hpr : p = r
        · exact Or.inl hpr
        · right
          rcases hi.anchoring.deep with hbr | ⟨i', hi', hle'⟩
          · rw [hbr, lineage_root hRoot] at hpb
            simp only [List.mem_singleton] at hpb
            exact absurd hpb hpr
          · have ⟨i, j, hix, hj, hle⟩ := lineage_index hRoot ht hi.anchoring n.base hv.base_mem p hpb hpr
            rw [hix.unique hi.anchoring.distinct hi'] at hle
            exact ⟨j, hj, by omega⟩
      refine finish _ (ht.of_headers rfl) (validated_at hpm rfl)
        ⟨hi.anchoring.distinct, hi.anchoring.rootOff, hi.anchoring.anchored, hi.anchoring.ordered, hdeep,
          hi.anchoring.lengthLe⟩ rfl rfl rfl fun a ha => ?_
      exact hneP a ha

theorem inv_rejected {r : HeaderAnchored} {sha256 : ByteArray → ByteArray} {iDToken : ByteArray}
    {accept : σ → HeaderAnchored → β → Except String σ} {installAt : HeaderAnchored → σ}
    {stack : List (ByteArray × List TXOutputTokenAnchor)} {m : Nat} {n : NodeForkChoice β σ}
    (hRoot : r.hashPrevious = none) (hi : Inv r sha256 iDToken accept installAt stack m n) (hash : ByteArray) :
    Inv r sha256 iDToken accept installAt stack m (n.handle sha256 iDToken accept installAt (.blockBTokenRejected hash)) := by
  have ⟨t, a, v, k, rj, _, _⟩ := backOff_spec hRoot hi hash
  exact inv_updateTip hRoot t a v k rj

theorem handle_hashesRejected (n : NodeForkChoice β σ) (sha256 : ByteArray → ByteArray) (iDToken : ByteArray)
    (accept : σ → HeaderAnchored → β → Except String σ) (installAt : HeaderAnchored → σ) (e : EventForkChoice β) :
    (n.handle sha256 iDToken accept installAt e).hashesRejected =
      n.hashesRejected ++ (match e with
        | .blockBTokenRejected hash => [hash]
        | _ => []) := by
  have hinsert : ∀ (hash : ByteArray) (winners : List TXOutputTokenAnchor) (c : NodeForkChoice β σ),
      (winners.foldl (fun (current : NodeForkChoice β σ) (anchor : TXOutputTokenAnchor) =>
        current.insertHeaderPlaceholder hash anchor) c).hashesRejected = c.hashesRejected := by
    intro hash winners
    induction winners with
    | nil => intro c; rfl
    | cons a winners ih =>
      intro c
      rw [List.foldl_cons, ih]
      unfold insertHeaderPlaceholder
      split <;> (try split) <;> (try split) <;> rfl
  have hresync : ∀ c : NodeForkChoice β σ, (c.resyncWhenBehindWindowStored installAt).hashesRejected = c.hashesRejected := by
    intro c
    unfold resyncWhenBehindWindowStored
    split <;> (try split) <;> (try split) <;> rfl
  cases e with
  | blockBitcoin hash anchors =>
    exact (updateTip_hashesRejected _ accept installAt).trans ((hresync _).trans ((hinsert hash _ n).trans (List.append_nil _).symm))
  | rollBackBlockBitcoin hash =>
    exact (updateTip_hashesRejected _ accept installAt).trans ((rollFold_hashesRejected _ n).trans (List.append_nil _).symm)
  | blockBToken hash block =>
    rw [List.append_nil]
    cases hf : n.findHeader hash with
    | none => simp only [handle, hf]
    | some _ =>
      cases hb : n.blocks.any fun (entry : ByteArray × β) => bytesEqual entry.1 hash with
      | true => simp only [handle, hf, hb]
      | false =>
        simp only [handle, hf, hb]
        exact updateTip_hashesRejected _ accept installAt
  | blockBTokenRejected hash =>
    refine (updateTip_hashesRejected _ accept installAt).trans ?_
    rcases backOff_cases n installAt hash with ⟨he, _⟩ | ⟨H, _, _, _, ⟨_, he⟩ | ⟨_, _, he⟩ | ⟨_, _, he⟩⟩ <;> rw [he] <;> rfl

theorem foldl_hashesRejected (sha256 : ByteArray → ByteArray) (iDToken : ByteArray)
    (accept : σ → HeaderAnchored → β → Except String σ) (installAt : HeaderAnchored → σ) :
    ∀ (events : List (EventForkChoice β)) (n : NodeForkChoice β σ),
      (∀ hash ∈ n.hashesRejected, hash ∈ (events.foldl (fun (node : NodeForkChoice β σ) (event : EventForkChoice β) =>
        node.handle sha256 iDToken accept installAt event) n).hashesRejected) ∧
      ∀ hash, EventForkChoice.blockBTokenRejected hash ∈ events →
        hash ∈ (events.foldl (fun (node : NodeForkChoice β σ) (event : EventForkChoice β) =>
          node.handle sha256 iDToken accept installAt event) n).hashesRejected
  | [], _ => ⟨fun _ h => h, fun _ h => by simp at h⟩
  | e :: events, n => by
    have ⟨ih1, ih2⟩ := foldl_hashesRejected sha256 iDToken accept installAt events (n.handle sha256 iDToken accept installAt e)
    have hstep := handle_hashesRejected n sha256 iDToken accept installAt e
    refine ⟨fun hash h => ih1 hash (by rw [hstep]; exact List.mem_append_left _ h), fun hash h => ?_⟩
    rcases List.mem_cons.mp h with h | h
    · subst h
      exact ih1 hash (by rw [hstep]; simp)
    · exact ih2 hash h

def stackNext (stack : List (ByteArray × List TXOutputTokenAnchor)) :
    EventForkChoice β → List (ByteArray × List TXOutputTokenAnchor)
  | .blockBitcoin hash anchors => stack ++ [(hash, anchors)]
  | .rollBackBlockBitcoin _ => stack.dropLast
  | .blockBToken _ _ => stack
  | .blockBTokenRejected _ => stack

def historyBitcoin (events : List (EventForkChoice β)) : List (ByteArray × List TXOutputTokenAnchor) × Nat :=
  events.foldl
    (fun (history : List (ByteArray × List TXOutputTokenAnchor) × Nat) (event : EventForkChoice β) =>
      (stackNext history.1 event, max history.2 (stackNext history.1 event).length))
    ([], 0)

def stackBitcoin (events : List (EventForkChoice β)) : List (ByteArray × List TXOutputTokenAnchor) :=
  (historyBitcoin events).1

def IsEventValid (hashBlockBitcoinRoot : ByteArray) (stack : List (ByteArray × List TXOutputTokenAnchor))
    (lengthMax : Nat) : EventForkChoice β → Prop
  | .blockBitcoin hash _ => hash ≠ hashBlockBitcoinRoot ∧ ∀ entry ∈ stack, entry.1 ≠ hash
  | .rollBackBlockBitcoin hash => ∃ anchors, stack.getLast? = some (hash, anchors) ∧ lengthMax ≤ stack.length + 5
  | .blockBToken _ _ => True
  | .blockBTokenRejected _ => True

def IsBitcoinStack (hashBlockBitcoinRoot : ByteArray) (events : List (EventForkChoice β)) : Prop :=
  ∀ eventsBefore event eventsAfter, events = eventsBefore ++ event :: eventsAfter →
    IsEventValid hashBlockBitcoinRoot (historyBitcoin eventsBefore).1 (historyBitcoin eventsBefore).2 event

def run (headerRoot : HeaderAnchored) (stateRoot : σ) (sha256 : ByteArray → ByteArray) (iDToken : ByteArray)
    (accept : σ → HeaderAnchored → β → Except String σ) (installAt : HeaderAnchored → σ)
    (events : List (EventForkChoice β)) : NodeForkChoice β σ :=
  events.foldl (fun (node : NodeForkChoice β σ) (event : EventForkChoice β) => node.handle sha256 iDToken accept installAt event)
    (create headerRoot stateRoot)

theorem inv_step {r : HeaderAnchored} {sha256 : ByteArray → ByteArray} {iDToken : ByteArray}
    {accept : σ → HeaderAnchored → β → Except String σ} {installAt : HeaderAnchored → σ}
    {stack : List (ByteArray × List TXOutputTokenAnchor)} {m : Nat} {n : NodeForkChoice β σ}
    (hRoot : r.hashPrevious = none) (hi : Inv r sha256 iDToken accept installAt stack m n) (event : EventForkChoice β)
    (hvalid : IsEventValid r.hashBlockBitcoin stack m event) :
    Inv r sha256 iDToken accept installAt (stackNext stack event) (max m (stackNext stack event).length)
      (n.handle sha256 iDToken accept installAt event) := by
  cases event with
  | blockBitcoin hash anchors => exact inv_blockBitcoin hRoot hi hash anchors hvalid.2 hvalid.1
  | rollBackBlockBitcoin hash =>
    have ⟨anchors, hl, hm⟩ := hvalid
    have ⟨ys, hys⟩ := List.getLast?_eq_some_iff.mp hl
    subst hys
    have hs : stackNext (ys ++ [(hash, anchors)]) (EventForkChoice.rollBackBlockBitcoin hash : EventForkChoice β) = ys := by
      simp [stackNext]
    have hle := hi.anchoring.lengthLe
    simp only [List.length_append, List.length_cons, List.length_nil] at hle hm
    rw [hs, Nat.max_eq_left (by omega)]
    exact inv_rollBack hRoot hi (by omega)
  | blockBToken hash block =>
    show Inv r sha256 iDToken accept installAt stack (max m stack.length) _
    rw [Nat.max_eq_left hi.anchoring.lengthLe]
    exact inv_blockBToken hRoot hi hash block
  | blockBTokenRejected hash =>
    show Inv r sha256 iDToken accept installAt stack (max m stack.length) _
    rw [Nat.max_eq_left hi.anchoring.lengthLe]
    exact inv_rejected hRoot hi hash

theorem inv_create {r : HeaderAnchored} {sha256 : ByteArray → ByteArray} {iDToken : ByteArray}
    {accept : σ → HeaderAnchored → β → Except String σ} {installAt : HeaderAnchored → σ} (stateRoot : σ) (hRoot : r.hashPrevious = none) :
    Inv r sha256 iDToken accept installAt [] 0 (create r stateRoot : NodeForkChoice β σ) := by
  have hmem : ∀ h, h ∈ (create r stateRoot : NodeForkChoice β σ).headers ↔ h = r := fun h => by
    simp [create]
  refine ⟨⟨by simp [create], fun h hh _ => (hmem h).mp hh, ?_, ?_⟩, ⟨by simp, by simp, ?_, ?_, Or.inl rfl, by simp⟩, ?_, ?_, fun e he => by simp [create] at he, fun _ _ _ => by simp [create]⟩
  · intro h hh z hz
    rw [(hmem h).mp hh, hRoot] at hz
    cases hz
  · intro h hh
    rw [(hmem h).mp hh]
    exact Nat.le_refl _
  · intro h hh hr
    exact absurd ((hmem h).mp hh) hr
  · intro h hh p hp _ hr
    exact absurd ((hmem p).mp hp) hr
  · refine ⟨(hmem r).mpr rfl, [], [], stateRoot, ?_, rfl⟩
    exact lineage_root hRoot
  · intro h hh hgt _ _ _
    rw [(hmem h).mp hh] at hgt
    exact absurd hgt (Nat.lt_irrefl _)

theorem inv_run {r : HeaderAnchored} {stateRoot : σ} {sha256 : ByteArray → ByteArray} {iDToken : ByteArray}
    {accept : σ → HeaderAnchored → β → Except String σ} {installAt : HeaderAnchored → σ} (hRoot : r.hashPrevious = none) :
    ∀ (events : List (EventForkChoice β)), IsBitcoinStack r.hashBlockBitcoin events →
      Inv r sha256 iDToken accept installAt (historyBitcoin events).1 (historyBitcoin events).2
        (run r stateRoot sha256 iDToken accept installAt events) := by
  suffices h : ∀ (k : Nat) (events : List (EventForkChoice β)), events.length = k →
      IsBitcoinStack r.hashBlockBitcoin events →
      Inv r sha256 iDToken accept installAt (historyBitcoin events).1 (historyBitcoin events).2
        (run r stateRoot sha256 iDToken accept installAt events) from
    fun events => h _ events rfl
  intro k
  induction k with
  | zero =>
    intro events hlen _
    have : events = [] := List.eq_nil_of_length_eq_zero hlen
    subst this
    exact inv_create stateRoot hRoot
  | succ k ih =>
    intro events hlen hv
    rcases List.eq_nil_or_concat events with rfl | ⟨l, e, rfl⟩
    · simp at hlen
    · rw [List.concat_eq_append] at hv hlen ⊢
      simp only [List.length_append, List.length_cons, List.length_nil] at hlen
      have hpre : IsBitcoinStack r.hashBlockBitcoin l := fun b ev a he => hv b ev (a ++ [e]) (by rw [he]; simp)
      have hlast := hv l e [] rfl
      have ihl := ih l (by omega) hpre
      have hrun : run r stateRoot sha256 iDToken accept installAt (l ++ [e]) =
          (run r stateRoot sha256 iDToken accept installAt l).handle sha256 iDToken accept installAt e := by
        simp [run, List.foldl_append]
      have hhist : historyBitcoin (l ++ [e]) = (stackNext (historyBitcoin l).1 e,
          max (historyBitcoin l).2 (stackNext (historyBitcoin l).1 e).length) := by
        simp [historyBitcoin, List.foldl_append]
      rw [hrun, hhist]
      exact inv_step hRoot ihl e hlast

theorem run_settled {headerRoot : HeaderAnchored} {stateRoot : σ} {sha256 : ByteArray → ByteArray} {iDToken : ByteArray}
    {accept : σ → HeaderAnchored → β → Except String σ} {installAt : HeaderAnchored → σ} (events : List (EventForkChoice β)) :
    (run headerRoot stateRoot sha256 iDToken accept installAt events).advanceBase accept =
      run headerRoot stateRoot sha256 iDToken accept installAt events := by
  suffices h : ∀ (k : Nat) (events : List (EventForkChoice β)), events.length = k →
      (run headerRoot stateRoot sha256 iDToken accept installAt events).advanceBase accept =
        run headerRoot stateRoot sha256 iDToken accept installAt events from
    h _ events rfl
  intro k
  induction k with
  | zero =>
    intro events hlen
    rw [List.eq_nil_of_length_eq_zero hlen]
    refine advanceBase_of_not ?_
    show ¬(headerRoot.height + COUNT_MAX_BLOCKS_STORED < headerRoot.height)
    omega
  | succ k ihk =>
    intro events hlen
    rcases List.eq_nil_or_concat events with rfl | ⟨l, e, rfl⟩
    · simp at hlen
    rw [List.concat_eq_append] at hlen ⊢
    simp only [List.length_append, List.length_cons, List.length_nil] at hlen
    have ih := ihk l (by omega)
    have hrun : run headerRoot stateRoot sha256 iDToken accept installAt (l ++ [e]) =
        (run headerRoot stateRoot sha256 iDToken accept installAt l).handle sha256 iDToken accept installAt e := by
      simp [run, List.foldl_append]
    rw [hrun]
    cases e with
    | blockBitcoin hash anchors => exact updateTip_idem _
    | rollBackBlockBitcoin hash => exact updateTip_idem _
    | blockBToken hash block =>
      cases hf : (run headerRoot stateRoot sha256 iDToken accept installAt l).findHeader hash with
      | none => simp only [handle, hf]; exact ih
      | some _ =>
        cases hb : (run headerRoot stateRoot sha256 iDToken accept installAt l).blocks.any
            fun (entry : ByteArray × β) => bytesEqual entry.1 hash with
        | true => simp only [handle, hf, hb]; exact ih
        | false => simp only [handle, hf, hb]; exact updateTip_idem _
    | blockBTokenRejected hash => exact updateTip_idem _

theorem invariant (headerRoot : HeaderAnchored) (stateRoot : σ) (sha256 : ByteArray → ByteArray) (iDToken : ByteArray)
    (accept : σ → HeaderAnchored → β → Except String σ) (installAt : HeaderAnchored → σ) (events : List (EventForkChoice β))
    (hRoot : headerRoot.hashPrevious = none) (hEvents : IsBitcoinStack headerRoot.hashBlockBitcoin events) :
    let node := run headerRoot stateRoot sha256 iDToken accept installAt events
    (node.headers.map HeaderAnchored.hash).Nodup ∧
      (∀ header ∈ node.headers, header ≠ headerRoot →
        ∃ previous ∈ node.headers, header.hashPrevious = some previous.hash ∧ previous.height + 1 = header.height) ∧
      node.base ∈ node.headers ∧ node.tip ∈ node.headers ∧ node.base ∈ node.getAncestors node.tip := by
  intro node
  have hi : Inv headerRoot sha256 iDToken accept installAt _ _ node := inv_run hRoot events hEvents
  have ⟨htip, A, path, _, hl, _⟩ := hi.validated
  refine ⟨hi.tree.unique, ?_, hi.validated.base_mem, htip, ?_⟩
  · intro h hh hr
    cases hp : h.hashPrevious with
    | none => exact absurd (hi.tree.rootOnly h hh hp) hr
    | some z =>
      have ⟨p, hpm, hph, hpe⟩ := hi.tree.linked h hh z hp
      exact ⟨p, hpm, by rw [hph], hpe⟩
  · rw [getAncestors_eq hi.tree htip, hl]
    simp

theorem tip_validated (headerRoot : HeaderAnchored) (stateRoot : σ) (sha256 : ByteArray → ByteArray) (iDToken : ByteArray)
    (accept : σ → HeaderAnchored → β → Except String σ) (installAt : HeaderAnchored → σ) (events : List (EventForkChoice β))
    (hRoot : headerRoot.hashPrevious = none) (hEvents : IsBitcoinStack headerRoot.hashBlockBitcoin events) :
    let node := run headerRoot stateRoot sha256 iDToken accept installAt events
    node.tip ∈ node.headers ∧ ∃ path, node.getPathFromBase node.tip = some path ∧
      (node.base :: path).getLast? = some node.tip ∧ (∀ header ∈ path, header ∈ node.headers) ∧
      Accepts node accept node.stateBase path (node.computeStateTip accept) := by
  intro node
  have hi : Inv headerRoot sha256 iDToken accept installAt _ _ node := inv_run hRoot events hEvents
  have ⟨htip, A, path, s, hl, hacc⟩ := hi.validated
  have hpath := getPathFromBase_of_lineage hi.tree htip hl
  have hstate : node.computeStateTip accept = s := by
    unfold computeStateTip
    rw [hpath]
    exact walk_accepts node.base hacc
  refine ⟨htip, path, hpath, ?_, fun x hx => lineage_sub node node.tip htip x (by rw [hl]; simp [hx]), hstate ▸ hacc⟩
  have e := List.dropLast_concat_getLast (List.cons_ne_nil node.base path)
  have ⟨A', hA'⟩ := lineage_last node node.tip
  have h2 : A' ++ [node.tip] = (A ++ (node.base :: path).dropLast) ++ [(node.base :: path).getLast (List.cons_ne_nil _ _)] := by
    rw [← hA', hl, List.append_assoc, e]
  have := (List.append_inj' h2 rfl).2
  simp only [List.cons.injEq, and_true] at this
  rw [← e, this]
  simp

theorem tip_longest (headerRoot : HeaderAnchored) (stateRoot : σ) (sha256 : ByteArray → ByteArray) (iDToken : ByteArray)
    (accept : σ → HeaderAnchored → β → Except String σ) (installAt : HeaderAnchored → σ) (events : List (EventForkChoice β))
    (hRoot : headerRoot.hashPrevious = none) (hEvents : IsBitcoinStack headerRoot.hashBlockBitcoin events) :
    let node := run headerRoot stateRoot sha256 iDToken accept installAt events
    ∀ header ∈ node.headers, header.height > node.tip.height →
      (∃ step ∈ node.getPathFromFork header, node.findBlock step = none) ∨
        (node.reinstallWhenForkBelowBase installAt header).getPathFromBase header = none ∨
        ∃ path, (node.reinstallWhenForkBelowBase installAt header).getPathFromBase header = some path ∧
          ∃ step ∈ path, node.findBlock step = none := by
  intro node header hh hgt
  have hi : Inv headerRoot sha256 iDToken accept installAt _ _ node := inv_run hRoot events hEvents
  by_cases hf : ((node.getPathFromFork header).all fun (step : HeaderAnchored) => (node.findBlock step).isSome) = true
  · right
    cases hp : (node.reinstallWhenForkBelowBase installAt header).getPathFromBase header with
    | none => exact Or.inl rfl
    | some path => exact Or.inr ⟨path, rfl, hi.longest header hh hgt hf path hp⟩
  · left
    refine Classical.byContradiction fun hno => hf (List.all_eq_true.mpr fun s hs => ?_)
    cases hb : node.findBlock s with
    | none => exact absurd ⟨s, hs, hb⟩ hno
    | some _ => rfl

theorem headers_anchored (headerRoot : HeaderAnchored) (stateRoot : σ) (sha256 : ByteArray → ByteArray) (iDToken : ByteArray)
    (accept : σ → HeaderAnchored → β → Except String σ) (installAt : HeaderAnchored → σ) (events : List (EventForkChoice β))
    (hRoot : headerRoot.hashPrevious = none) (hEvents : IsBitcoinStack headerRoot.hashBlockBitcoin events) :
    let node := run headerRoot stateRoot sha256 iDToken accept installAt events
    ∀ header ∈ node.headers, header ≠ headerRoot →
      ∃ blockBitcoin ∈ stackBitcoin events, blockBitcoin.1 = header.hashBlockBitcoin ∧
        ∃ anchor ∈ drawAnchorsWinner sha256 blockBitcoin.1 blockBitcoin.2,
          anchor.iDToken = iDToken ∧ anchor.hashBlockReferenced = header.hash := by
  intro node
  exact (inv_run (stateRoot := stateRoot) (accept := accept) (installAt := installAt) (sha256 := sha256)
    (iDToken := iDToken) hRoot events hEvents).anchoring.anchored

theorem foldl_cutOff_blocks : ∀ (roots : List HeaderAnchored) (c : NodeForkChoice β σ), c.blocks = [] →
    (roots.foldl cutOff c).blocks = []
  | [], _, h => h
  | R :: roots, c, h => foldl_cutOff_blocks roots (c.cutOff R) (by
      show c.blocks.filter _ = []
      rw [h]
      rfl)

theorem longest_grow {r : HeaderAnchored} {installAt : HeaderAnchored → σ} {n c : NodeForkChoice β σ} (htc : Tree r c)
    (hs : Shrinks c n) (htip : n.tip = c.tip) (hb : n.base = c.base) (hm : n.tip ∈ n.headers) (hk : Known n)
    (hblocks : c.blocks = n.blocks) (hnew : ∀ x ∈ c.headers, x ∉ n.headers → ∀ h ∈ n.headers, h.hash ≠ x.hash)
    (hl : Longest n installAt) : Longest c installAt := by
  have hfb : ∀ s, c.findBlock s = n.findBlock s := fun s => by unfold findBlock; rw [hblocks]
  intro h hh hgt hfork path hp
  by_cases hn : h ∈ n.headers
  · have hforkEq := getPathFromFork_congr htc hs htip hm hn
    have hrEq := reinstall_congr htc hs hb installAt hn
    have hfork' : ((n.getPathFromFork h).all fun (step : HeaderAnchored) => (n.findBlock step).isSome) = true := by
      rw [hforkEq]
      rw [List.all_eq_true] at hfork ⊢
      intro s hs'
      rw [← hfb]
      exact hfork s hs'
    have ⟨step, hstep, hnone⟩ := hl h hn (htip ▸ hgt) hfork' path (hrEq.trans hp)
    exact ⟨step, hstep, by rw [hfb]; exact hnone⟩
  · exfalso
    have hctip : c.tip ∈ c.headers := htip ▸ hs.sub.subset hm
    have hnotanc : c.isAncestorOfTip h = false := by
      cases hi : c.isAncestorOfTip h with
      | false => rfl
      | true =>
        have ⟨a, ha, hah⟩ := (isAncestorOfTip_iff htc hctip h).mp hi
        rw [← htip, ← hs.lineage htc n.tip hm] at ha
        exact absurd hah (hnew h hh hn a (lineage_sub n n.tip hm a ha))
    have hmem : h ∈ c.getPathFromFork h := by
      unfold getPathFromFork
      rw [getAncestors_eq htc hh]
      exact mem_dropWhile_of _ (mem_lineage_self c h) hnotanc
    have hsome := List.all_eq_true.mp hfork h hmem
    cases hf : c.findBlock h with
    | none => rw [hf] at hsome; cases hsome
    | some b =>
      unfold findBlock at hf
      cases he : c.blocks.find? (fun (entry : ByteArray × β) => bytesEqual entry.1 h.hash) with
      | none => rw [he] at hf; cases hf
      | some e =>
        have hem := List.mem_of_find?_eq_some he
        have heh := List.find?_some he
        simp only [bytesEqual_eq, decide_eq_true_eq] at heh
        rw [hblocks] at hem
        have ⟨g, hg, hge⟩ := hk e hem
        exact hnew h hh hn g hg (hge.trans heh)

theorem resync_exactly (headerRoot : HeaderAnchored) (stateRoot : σ) (sha256 : ByteArray → ByteArray) (iDToken : ByteArray)
    (accept : σ → HeaderAnchored → β → Except String σ) (installAt : HeaderAnchored → σ) (events : List (EventForkChoice β))
    (hash : ByteArray) (anchors : List TXOutputTokenAnchor) (hRoot : headerRoot.hashPrevious = none)
    (hEvents : IsBitcoinStack headerRoot.hashBlockBitcoin (events ++ [.blockBitcoin hash anchors])) :
    let node := run headerRoot stateRoot sha256 iDToken accept installAt events
    let inserted := ((drawAnchorsWinner sha256 hash anchors).filter fun (anchor : TXOutputTokenAnchor) =>
      bytesEqual anchor.iDToken iDToken).foldl
        (fun (current : NodeForkChoice β σ) (anchor : TXOutputTokenAnchor) => current.insertHeaderPlaceholder hash anchor) node
    let nodeNext := run headerRoot stateRoot sha256 iDToken accept installAt (events ++ [.blockBitcoin hash anchors])
    (∀ tallest, findTallest inserted.headers inserted.preferenceResync = some tallest →
      node.tip.height + COUNT_MAX_BLOCKS_STORED < tallest.height →
        nodeNext.base ≠ node.base ∧ nodeNext.blocks = [] ∧ nodeNext.base ∈ inserted.getAncestors tallest ∧
        nodeNext.base.height = tallest.height - COUNT_MAX_BLOCKS_STORED ∧ nodeNext.stateBase = installAt nodeNext.base ∧
        nodeNext.tip = nodeNext.base) ∧
    ((¬∃ tallest, findTallest inserted.headers inserted.preferenceResync = some tallest ∧
      node.tip.height + COUNT_MAX_BLOCKS_STORED < tallest.height) →
        nodeNext.base = node.base ∧ nodeNext.stateBase = node.stateBase) := by
  intro node inserted nodeNext
  have hpre : IsBitcoinStack headerRoot.hashBlockBitcoin events := fun b ev a he =>
    hEvents b ev (a ++ [.blockBitcoin hash anchors]) (by rw [he]; simp)
  have hlast := hEvents events (.blockBitcoin hash anchors) [] rfl
  have hi : Inv headerRoot sha256 iDToken accept installAt _ _ node := inv_run hRoot events hpre
  have ⟨h1, h2, h3, h4, h5, h6, h7, h8, h9⟩ := inserted_spec (accept := accept) (anchors := anchors) hi.tree hi.anchoring hi.validated
    hlast.2 hlast.1
    ((drawAnchorsWinner sha256 hash anchors).filter fun (anchor : TXOutputTokenAnchor) => bytesEqual anchor.iDToken iDToken)
    (winners_le_one sha256 hash anchors iDToken)
    (fun a ha => by
      simp only [List.mem_filter, bytesEqual_eq, decide_eq_true_eq] at ha
      exact ha)
  have hnext : nodeNext = (inserted.resyncWhenBehindWindowStored installAt).updateTip accept installAt := by
    show run headerRoot stateRoot sha256 iDToken accept installAt (events ++ [.blockBitcoin hash anchors]) = _
    simp only [run, List.foldl_append, List.foldl_cons, List.foldl_nil]
    rfl
  rcases resync_cases installAt h1 h3.1 with ⟨T, baseNew, hT, hgt, hbl, hbh, hanc, heq⟩ | ⟨hno, heq⟩
  · let c2 : NodeForkChoice β σ :=
      { inserted with blocks := [], base := baseNew, stateBase := installAt baseNew, tip := baseNew }
    have ⟨t2, _, v2⟩ := resync_spec (accept := accept) installAt hRoot h1 h2 h3
    rw [heq] at t2 v2
    have hlong : Longest c2 installAt := by
      intro h hh hgt' _ path hp
      have hR := reinstall_headers c2 installAt h
      have htR : Tree headerRoot (c2.reinstallWhenForkBelowBase installAt h) := t2.of_headers hR.1
      have hhR : h ∈ (c2.reinstallWhenForkBelowBase installAt h).headers := by rw [hR.1]; exact hh
      have hvR := reinstall_validated (accept := accept) (installAt := installAt) t2 v2 hh
      have ⟨A, hA⟩ := lineage_of_getPathFromBase htR hhR hvR.base_mem hp
      have hbh2 : (c2.reinstallWhenForkBelowBase installAt h).base.height < h.height := by
        rcases reinstall_cases installAt t2 hh with ⟨_, he⟩ | ⟨_, B, _, _, hBh, he⟩ | ⟨_, he⟩
        · rw [he]; exact hgt'
        · rw [he]
          show B.height < h.height
          have : BITCOIN_REORG_MARGIN = 6 := rfl
          have : c2.tip.height < h.height := hgt'
          omega
        · rw [he]; exact hgt'
      cases path with
      | nil =>
        have ⟨A', hA'⟩ := lineage_last (c2.reinstallWhenForkBelowBase installAt h) h
        rw [hA'] at hA
        have := (List.append_inj' hA rfl).2
        simp only [List.cons.injEq, and_true] at this
        rw [← this] at hbh2
        exact absurd hbh2 (Nat.lt_irrefl _)
      | cons s _ => exact ⟨s, by simp, rfl⟩
    have ⟨_, d1, d2, d3, _⟩ := dropForksDeep_spec t2 v2
    have hn : nodeNext = c2.dropForksDeep := by
      rw [hnext, heq, updateTip_of_longest hlong]
      refine advanceBase_of_not ?_
      rw [d1, d2]
      show ¬(baseNew.height + COUNT_MAX_BLOCKS_STORED < baseNew.height)
      omega
    refine ⟨fun tallest hT' hgtNode => ?_, fun hno' => absurd ⟨T, hT, by rw [← h4]; exact hgt⟩ hno'⟩
    rw [hT] at hT'
    cases hT'
    have hbase : nodeNext.base = baseNew := by rw [hn, d2]
    have ⟨htip, A, path, _, hl, _⟩ := hi.validated
    have hbh' := (lineage_height node node.tip node.base (by rw [hl]; simp)).1
    refine ⟨fun he => ?_, ?_, ?_, ?_, ?_, ?_⟩
    · rw [hbase] at he
      rw [← he, hbh] at hbh'
      omega
    · rw [hn]
      exact foldl_cutOff_blocks _ c2 rfl
    · rw [hbase]
      exact hanc
    · rw [hbase]
      exact hbh
    · rw [hbase, hn, d3]
    · rw [hbase, hn, d1]
  · refine ⟨fun tallest hT' hgt' => absurd ⟨tallest, hT', by rw [h4]; exact hgt'⟩ hno, fun _ => ?_⟩
    have hlI : Longest inserted installAt :=
      longest_grow h1 h8 h4.symm h5.symm hi.validated.1 hi.known h7 h9 hi.longest
    have ⟨_, d1, d2, d3, _⟩ := dropForksDeep_spec h1 h3
    have hsettled := settled_of_fixed hi.tree hi.validated (run_settled events)
    rw [hnext, heq, updateTip_of_longest hlI, advanceBase_of_not (by rw [d1, d2, h4, h5]; omega)]
    exact ⟨d2.trans h5, d3.trans h6⟩


theorem tip_not_rejected (headerRoot : HeaderAnchored) (stateRoot : σ) (sha256 : ByteArray → ByteArray) (iDToken : ByteArray)
    (accept : σ → HeaderAnchored → β → Except String σ) (installAt : HeaderAnchored → σ) (events : List (EventForkChoice β))
    (hRoot : headerRoot.hashPrevious = none) (hEvents : IsBitcoinStack headerRoot.hashBlockBitcoin events) :
    let node := run headerRoot stateRoot sha256 iDToken accept installAt events
    ∀ header ∈ node.getAncestors node.tip, header ≠ headerRoot → EventForkChoice.blockBTokenRejected header.hash ∉ events := by
  intro node header hh hr he
  have hi : Inv headerRoot sha256 iDToken accept installAt _ _ node := inv_run hRoot events hEvents
  have htip := hi.validated.1
  rw [getAncestors_eq hi.tree htip] at hh
  exact hi.rejected header (lineage_sub node node.tip htip header hh) hr
    ((foldl_hashesRejected sha256 iDToken accept installAt events (create headerRoot stateRoot)).2 header.hash he)

end NodeForkChoice

end BTokenModel
