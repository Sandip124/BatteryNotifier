------------------------- MODULE NotificationService -------------------------
(* A model of BatteryNotifier.Core/Services/NotificationService.cs.          *)
(* Each action is one section that holds _lock. Time is not counted: the     *)
(* throttle window is open or closed, and the timer may fire at any moment.  *)
EXTENDS Naturals, FiniteSets

CONSTANTS
    Ids,                (* notifications that may be published, one time each *)
    Critical,           (* the ids that have critical priority                *)
    PauseClearsPending, (* TRUE in the code. FALSE is the bug before the fix  *)
    FlushIsOneStep      (* TRUE in the code. FALSE is the bug before the fix  *)

VARIABLES published, pending, handled, paused, throttled, timer, emitted

vars == <<published, pending, handled, paused, throttled, timer, emitted>>

(* timer: "none" is _flushTimer = null, "flushed" exists only in the old code *)
(* emitted: the last id shown and whether the user had paused at that moment *)
Nothing == [id |-> 0, whilePaused |-> FALSE]

TypeOK ==
    /\ published \subseteq Ids /\ pending \subseteq published /\ handled \subseteq published
    /\ paused \in BOOLEAN /\ throttled \in BOOLEAN
    /\ timer \in {"none", "set", "flushed"}
    /\ emitted \in [id : Ids \cup {0}, whilePaused : BOOLEAN]

Init ==
    /\ published = {} /\ pending = {} /\ handled = {}
    /\ paused = FALSE /\ throttled = FALSE /\ timer = "none" /\ emitted = Nothing

Emit(id) == emitted' = [id |-> id, whilePaused |-> paused] /\ throttled' = TRUE

PublishNotification(id) ==
    /\ id \in Ids \ published
    /\ published' = published \cup {id}
    /\ UNCHANGED paused
    /\ IF id \in Critical \/ (~paused /\ ~throttled)
         THEN Emit(id) /\ handled' = handled \cup {id} /\ UNCHANGED <<pending, timer>>
       ELSE IF paused
         THEN handled' = handled \cup {id} /\ UNCHANGED <<pending, throttled, timer, emitted>>
       ELSE /\ pending' = pending \cup {id}
            /\ timer' = IF timer = "none" THEN "set" ELSE timer
            /\ UNCHANGED <<handled, throttled, emitted>>

(* One of the pending notifications is shown, and it stands for all of them. *)
ShowOnePending ==
    /\ IF pending = {}
         THEN UNCHANGED <<emitted, throttled>>
         ELSE \E id \in pending : Emit(id)
    /\ handled' = handled \cup pending
    /\ pending' = {}
    /\ UNCHANGED <<published, paused>>

FlushPendingNotifications ==
    /\ timer = "set"
    /\ timer' = IF FlushIsOneStep THEN "none" ELSE "flushed"
    /\ ShowOnePending

ForgetTimer ==
    /\ timer = "flushed" /\ timer' = "none"
    /\ UNCHANGED <<published, pending, handled, paused, throttled, emitted>>

PauseNotifications ==
    /\ ~paused /\ paused' = TRUE
    /\ IF PauseClearsPending
         THEN handled' = handled \cup pending /\ pending' = {}
         ELSE UNCHANGED <<handled, pending>>
    /\ UNCHANGED <<published, throttled, timer, emitted>>

ResumeNotifications ==
    /\ paused /\ paused' = FALSE
    /\ UNCHANGED <<published, pending, handled, throttled, timer, emitted>>

ThrottleEnds ==
    /\ throttled /\ throttled' = FALSE
    /\ UNCHANGED <<published, pending, handled, paused, timer, emitted>>

Next ==
    \/ \E id \in Ids : PublishNotification(id)
    \/ FlushPendingNotifications \/ ForgetTimer
    \/ PauseNotifications \/ ResumeNotifications \/ ThrottleEnds

(* Fairness: the timer fires in the end. The user never has to do anything.  *)
Spec == Init /\ [][Next]_vars /\ WF_vars(FlushPendingNotifications) /\ WF_vars(ForgetTimer)

-----------------------------------------------------------------------------
(* Safety: while paused, only a critical notification is shown.              *)
PausedMeansSilent == emitted.whilePaused => emitted.id \in Critical

(* Liveness: a queued notification does not stay in the queue for good.      *)
NothingIsStranded == \A id \in Ids : (id \in pending) ~> (id \in handled)

(* These must be FALSE. They show that the interesting states are reached.   *)
NeverQueued == pending = {}
NeverShownWhilePaused == ~emitted.whilePaused
=============================================================================
