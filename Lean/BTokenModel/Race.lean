namespace BTokenModel

inductive Slot where
  | attacker
  | honest
  | wasted
  deriving DecidableEq

structure StateRace where
  lead : Int
  countHonest : Nat
  countAttacker : Nat

def stepRace (state : StateRace) : Slot → StateRace
  | .attacker => { state with lead := state.lead + 1, countAttacker := state.countAttacker + 1 }
  | .honest => { state with lead := state.lead - 1, countHonest := state.countHonest + 1 }
  | .wasted => state

def startRace (leadStart : Int) : StateRace :=
  { lead := leadStart, countHonest := 0, countAttacker := 0 }

def runRace (state : StateRace) : List Slot → List StateRace
  | [] => [state]
  | slot :: slots => state :: runRace (stepRace state slot) slots

def isReversal (countConfirmations : Nat) (state : StateRace) : Prop :=
  countConfirmations ≤ state.countHonest ∧ 0 ≤ state.lead

def isForged (countConfirmations : Nat) (state : StateRace) : Prop :=
  countConfirmations ≤ state.countAttacker ∧ 0 ≤ state.lead

end BTokenModel
