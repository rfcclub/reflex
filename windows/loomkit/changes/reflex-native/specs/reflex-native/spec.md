# Compatibility contract

## ADDED Requirements

### Requirement: Preserve Reflex decisions
The Windows client SHALL delegate scheduling and routing to the pinned daemon.

#### Scenario: A1 verbatim dispatch
- **WHEN** a pinned Mac target receives Vietnamese text, line breaks and an image through Ask
- **THEN** the delivered content matches the upstream fixture and the number of unintended dispatches = 0

#### Scenario: A2 uncertainty and cancellation
- **WHEN** the decision is unsure or the user cancels before the pending deadline
- **THEN** automatic dispatch count = 0 and the UI exposes the upstream choice or cancelled state

### Requirement: Preserve control and status
The client SHALL keep machine, pane and question identity distinct.

#### Scenario: B1 same terminal number
- **WHEN** t7 and mini/t7 exist and a user answers a blocked item for mini/t7
- **THEN** only that item receives the selected key and writes to local t7 = 0

#### Scenario: B2 stale state
- **WHEN** a remote connection fails during an answer and later reconnects
- **THEN** automatic resends = 0 and the reconciled display matches fresh daemon state

#### Scenario: B3 status vocabulary
- **WHEN** a fixture contains idle, working, blocked, done and an unknown future state
- **THEN** Windows rendering matches Mac semantics and the future state maps to unknown

### Requirement: Preserve terminal ownership
The desktop SHALL act as a viewer of persistent hc terminals.

#### Scenario: C1 lifecycle
- **WHEN** the viewer closes and the GUI restarts
- **THEN** the same running terminal remains attachable and duplicate processes = 0

#### Scenario: C2 observers
- **WHEN** a phone observes an active desktop terminal
- **THEN** observer writes and unauthorized resize events = 0

#### Scenario: C3 input modes
- **WHEN** an attached Windows program changes input modes and emits device queries
- **THEN** duplicate terminal replies in shell input = 0 and keyboard events match negotiated mode

### Requirement: Preserve Meniscus
The Windows UI SHALL follow the Mac experience and native accessibility settings.

#### Scenario: D1 edge interaction
- **WHEN** an agent blocks while another app has keyboard focus
- **THEN** the corresponding Peek appears and focus changes before explicit activation = 0

#### Scenario: D2 targeting and exit
- **WHEN** the user pins a target, previews a dispatch and presses Escape
- **THEN** the resulting selection and pending state match the recorded Mac interaction
