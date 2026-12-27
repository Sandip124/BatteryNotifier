---
name: verify-notifications
description: Check the TLA+ model of the notification queue. Use when changing NotificationService (pause, resume, throttle, flush timer or locking), or when a notification is lost or appears while paused.
---

# Verify notifications

`verification/NotificationService.tla` models `BatteryNotifier.Core/Services/NotificationService.cs`.
TLC visits every order of publish, flush, pause, resume and throttle end, for four notifications, one of
them critical.

Run `./verification/verify.sh`. It needs Java 11 and takes a few seconds. Every line must start with `ok`.

| Line | Meaning |
|---|---|
| `code` | The model of today's code keeps both properties |
| `old-pause`, `old-flush` | Two bugs that were fixed. TLC must still find them, or the properties check nothing |
| `reaches-queue`, `reaches-paused` | The interesting states are reached |

## When you change `NotificationService`

1. Each action in the model is one section that holds `_lock`. If you split, join or add a section, do the
   same to the action of that name.
2. Run the script. If a property fails, read the trace: it is a list of steps that breaks the code. Fix the
   code. Do not weaken the property.
3. If you fixed a new bug, add the broken version as a constant and a line in `verify.sh`.

If the steps are hard to follow, draw the states with `/statechart`.

## Covered

In sync with the commit that last changed both files: `git log -1 -- verification/NotificationService.tla`.

- Covered: `PublishNotification`, `FlushPendingNotifications`, `PauseNotifications`, `ResumeNotifications`.
- Not covered: how long a pause or the throttle lasts, which pending notification wins, `Dispose`,
  `ClearPendingNotifications`, and everything after `NotificationReceived` (the card, the sound, the flash).
- The link between the model and the code is this list and a reader. Nothing checks it.
