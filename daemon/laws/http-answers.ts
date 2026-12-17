// The HTTP boundary must resolve before calling the actor. In every case
// a fresh question with the requested pane and key may be in the inbox.
import {bool, fun} from 'gdp-wired'
import {resolveHttpAnswer} from '../src/http-answer.ts'
import {read} from '../src/js.ts'
import type {Entry} from './kit.ts'

const resolution = (fallback = false) =>
  fun('HTTP answer resolution')
    .inputs({live: bool, hint: bool, samePane: bool, knownKey: bool, pending: bool})
    .returns(({live, hint, samePane, knownKey, pending}) => {
      const exact = live.and(hint.not().or(samePane))
      const match = fallback ? exact.or(live.not().and(hint)) : exact
      return {accepted: match.and(knownKey).and(pending.not())}
    })

const model = resolution()
const stale = (m: typeof model) => m.law('stale_id_never_retargets',
  ({live}) => [live.not()], ({accepted}) => accepted.not())

function json(value: object) {
  const parsed = read(JSON.stringify(value))
  if (!parsed.ok) throw Error(parsed.msg)
  return parsed.v
}

const held = () => model.compare(({live, hint, samePane, knownKey, pending}) => {
  const options = [{key: '1', label: 'Yes'}]
  const state = json({
    inbox: [{id: 1, kind: 'ask', pane: 't7', options}, {id: 3, kind: 'ask', pane: 'mini/t7', options}],
    pending: pending ? [{item: 3}] : [],
  })
  const body = json({item: live ? 3 : 2, pane: hint ? (samePane ? 'mini/t7' : 't7') : undefined, key: knownKey ? '1' : '?'})
  const result = resolveHttpAnswer(state, body)
  return {accepted: result.ok}
})

export const entries: Entry[] = [{
  area: 'HTTP answer resolution',
  decisions: [
    stale(model),
    model.law('contradictory_pane_never_accepted',
      ({hint, samePane}) => [hint, samePane.not()], ({accepted}) => accepted.not()),
    model.law('pending_or_unknown_choice_rejected',
      ({knownKey, pending}) => [pending.or(knownKey.not())], ({accepted}) => accepted.not()),
    model.law('exact_unanswered_choice_accepted',
      ({live, hint, samePane, knownKey, pending}) => [live, hint.not().or(samePane), knownKey, pending.not()],
      ({accepted}) => accepted),
  ],
  broken: [{what: 'substitute the latest question on the hinted pane', decision: stale(resolution(true))}],
  held: [{against: 'resolveHttpAnswer with colliding t7 addresses', run: held, exhaustive: true}],
}]
