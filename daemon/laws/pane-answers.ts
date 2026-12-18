// Two ask cards share a key and terminal number. Model the actor after HTTP
// item resolution, from answer through optional cancellation to the due tick.
import {bool, fun} from 'gdp-wired'
import {step} from '../src/core.ts'
import {emptyState, type Item} from '../src/model.ts'
import type {Entry} from './kit.ts'

const delivery = (firstMatch = false) =>
  fun('machine-qualified answers')
    .inputs({remote: bool, remoteFirst: bool, known: bool, validKey: bool, undo: bool})
    .returns(({remote, remoteFirst, known, validKey, undo}) => {
      const send = known.and(validKey).and(undo.not())
      const target = firstMatch ? remoteFirst : remote
      return {localRun: send.and(target.not()), remoteRun: send.and(target)}
    })

const correct = delivery()
const remoteOnly = (model: typeof correct) =>
  model.law('remote_answer_keeps_machine',
    ({remote, known, validKey, undo}) => [remote, known, validKey, undo.not()],
    ({localRun, remoteRun}) => remoteRun.and(localRun.not()))

const card = (id: number, pane: string): Item => ({
  id, pane, kind: 'ask', agent: 'claude', title: 'Continue?', body: '', at: 0,
  opts: [{key: '1', label: 'Yes', action: {type: 'press', pane, key: '1'}}],
})

const held = () => correct.compare(({remote, remoteFirst, known, validKey, undo}) => {
  const local = card(1, 't7')
  const mac = card(2, 'mini/t7')
  const inbox = remoteFirst ? [mac, local] : [local, mac]
  const start = {...emptyState(10), next: 3, inbox}
  const item = known ? (remote ? mac.id : local.id) : 99
  const answer = step(start, {m: 'answer', item, key: validKey ? '1' : '?'})
  const beforeTick = undo ? step(answer.state, {m: 'cancel', id: start.next}) : undefined
  const tick = step(beforeTick?.state ?? answer.state, {m: 'tick', now: 10})
  const sent = [...answer.run, ...(beforeTick?.run ?? []), ...tick.run]
  const press = (pane: string) => sent.some(({action}) => action.type === 'press' && action.pane === pane)
  return {localRun: press(local.pane), remoteRun: press(mac.pane)}
})

export const entries: Entry[] = [{
  area: 'machine-qualified answers',
  decisions: [
    remoteOnly(correct),
    correct.law('local_answer_stays_local',
      ({remote, known, validKey, undo}) => [remote.not(), known, validKey, undo.not()],
      ({localRun, remoteRun}) => localRun.and(remoteRun.not())),
    correct.law('invalid_or_cancelled_answer_sends_nothing',
      ({known, validKey, undo}) => [known.not().or(validKey.not()).or(undo)],
      ({localRun, remoteRun}) => localRun.not().and(remoteRun.not())),
  ],
  broken: [{what: 'choose the first pane with the same terminal number', decision: remoteOnly(delivery(true))}],
  held: [{against: 'Core.step answer, cancel and tick', run: held, exhaustive: true}],
}]
