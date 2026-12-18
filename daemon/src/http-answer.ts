// An answer belongs to the question the user saw, not to the next question
// that happens to use the same key. Older clients may omit the pane hint.
import * as Js from './js.ts'

type Answer = {item: number; pane: string; key: string; label: string}

export function resolveHttpAnswer(state: Js.J, body: Js.J): Js.Res<Answer> {
  const item = Js.asU32(Js.get(body, 'item'), 0)
  const inbox = Js.get(state, 'inbox')
  const pending = Js.get(state, 'pending')
  if (inbox?.t !== 'arr' || pending?.t !== 'arr') return Js.fail(409, 'inbox unavailable')
  const card = inbox.items.find(i => Js.asU32(Js.get(i, 'id'), 0) === item)
  if (!item || !card) return Js.fail(404, 'no such item')

  const pane = Js.textAt(card, 'pane')
  const hint = Js.get(body, 'pane')
  if (hint && (hint.t !== 'str' || (hint.v && hint.v !== pane))) return Js.fail(409, 'item pane changed')
  const key = Js.textAt(body, 'key')
  const option = Js.asList(Js.get(card, 'options')).find(o => Js.textAt(o, 'key') === key)
  if (!option) return Js.fail(400, 'no such option')

  // An accepted answer stays visible during undo. A second click or a retry
  // following a lost response must not put another dispatch in the queue.
  if (pending.items.some(d => Js.asU32(Js.get(d, 'item'), 0) === item)) return Js.fail(409, 'answer already pending')
  return Js.done({item, pane, key, label: Js.textAt(option, 'label').trim()})
}
