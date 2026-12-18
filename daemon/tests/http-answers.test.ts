// Exercise the actual /api/answer route, not just Core.step. Keep the actor
// in memory; no daemon startup, network, gate activity or terminal writes.
import {expect, test} from 'bun:test'
import {step} from '../src/core.ts'
import {parse} from '../src/http.ts'
import {Daemon} from '../src/main.ts'
import {emptyState, type Item, type Msg, type State} from '../src/model.ts'

function card(id: number, pane: string): Item {
  return {
    id, pane, kind: 'ask', agent: 'claude', title: 'Question ' + id, body: '', at: 0,
    opts: [
      {key: '1', label: 'Yes', action: {type: 'press', pane, key: '1'}},
      {key: '2', label: 'No', action: {type: 'press', pane, key: '2'}},
    ],
  }
}

function fixture(inbox = [card(1, 't7'), card(3, 'mini/t7')], reject = false) {
  let state: State = {...emptyState(50), next: 4, inbox}
  const effects: string[] = []
  const daemon: Daemon = Object.assign(Object.create(Daemon.prototype), {
    cfg: {token: 'fixture'},
    askText(msg: Msg) {
      if (reject && msg.m === 'answer') return JSON.stringify({ok: false, error: 'no such item'})
      const out = step(state, msg)
      state = out.state
      if (out.reply.r !== 'text' || out.run.length) throw Error('unexpected actor output')
      return out.reply.json
    },
    noteAction: (pane: string) => effects.push('action ' + pane),
    feed: {onUserSentToPane: (pane: string) => effects.push('feed ' + pane)},
    gate: {
      noteUserVeto: (pane: string) => effects.push('veto ' + pane),
      noteUserTurn: (pane: string) => effects.push('turn ' + pane),
    },
  })
  const post = async (body: object, path = '/api/answer') => {
    const req = parse('POST ' + path + ' HTTP/1.1\r\nX-Reflex-Token: fixture\r\n\r\n' + JSON.stringify(body))
    const raw = String(await daemon.dispatch(req))
    expect(raw.startsWith('HTTP/1.1 200 ')).toBe(true)
    return JSON.parse(raw.slice(raw.indexOf('\r\n\r\n') + 4))
  }
  return {post, effects, state: () => state}
}

test('a stale click cannot answer the next question using the same pane and key', async () => {
  const f = fixture()
  const before = f.state()
  const rejected = await f.post({item: 2, pane: 'mini/t7', key: '2'})
  expect(rejected).toEqual({ok: false, error: 'no such item'})
  expect(f.state()).toBe(before)
  expect(f.effects).toEqual([])
})

test('an exact item ID cannot override a contradictory machine', async () => {
  for (const pane of ['t7', 'studio/t7']) {
    const f = fixture()
    const before = f.state()
    expect((await f.post({item: 3, pane, key: '1'})).ok).toBe(false)
    expect(f.state()).toBe(before)
    expect(f.effects).toEqual([])
  }
})

test('missing ID or invalid choice has no action or gate effects', async () => {
  for (const body of [{item: 3, key: '?'}, {key: '1'}, {item: 0, key: '1'}]) {
    const f = fixture()
    const before = f.state()
    expect((await f.post({...body, pane: 'mini/t7'})).ok).toBe(false)
    expect(f.state()).toBe(before)
    expect(f.effects).toEqual([])
  }
})

test('an actor rejection must not be reported as accepted or affect the gate', async () => {
  const f = fixture(undefined, true)
  const result = await f.post({item: 3, pane: 'mini/t7', key: '2'})
  expect(result).toEqual({ok: false, error: 'no such item'})
  expect(f.effects).toEqual([])
})

test('an answer in its undo window is not scheduled twice; cancel allows a fresh choice', async () => {
  const f = fixture()
  const first = await f.post({item: 3, pane: 'mini/t7', key: '2'})
  expect(first).toMatchObject({ok: true, item: 3, action: {type: 'press', pane: 'mini/t7', key: '2'}})
  for (const key of ['2', '1']) expect((await f.post({item: 3, pane: 'mini/t7', key})).ok).toBe(false)
  expect(f.effects).toEqual(['action mini/t7', 'veto mini/t7'])
  expect(f.state().pending).toHaveLength(1)
  expect((await f.post({id: first.id}, '/api/cancel')).cancelled).toBe(true)
  expect(step(f.state(), {m: 'tick', now: 50}).run).toEqual([])
  const retry = await f.post({item: 3, pane: 'mini/t7', key: '1'})
  expect(retry.id).not.toBe(first.id)
  const due = step(f.state(), {m: 'tick', now: 50})
  expect(due.run.map(d => d.action)).toEqual([{type: 'press', pane: 'mini/t7', key: '1'}])
  expect(due.state.inbox.map(i => i.id)).toEqual([1])
  expect(f.effects.slice(2)).toEqual(['action mini/t7', 'turn mini/t7'])
})

test('exact item and key still work without a pane hint, including route choices', async () => {
  const f = fixture()
  expect((await f.post({item: '1', key: '1'})).action.pane).toBe('t7')
  const route = fixture([{...card(1, ''), kind: 'route', opts: [
    {key: 'r', label: 'Route', action: {type: 'prompt', pane: 'mini/t7', text: 'xin chào'}},
  ]}])
  expect((await route.post({item: 1, pane: '', key: 'r'})).action).toEqual({type: 'prompt', pane: 'mini/t7', text: 'xin chào'})
  expect(route.effects).toEqual([])
})

test('free-form sends still dispatch without an inbox item', async () => {
  const f = fixture()
  const sent = await f.post({pane: 'mini/t7', text: 'xin chào'}, '/api/send')
  expect(sent).toMatchObject({item: 0, action: {type: 'prompt', pane: 'mini/t7', text: 'xin chào'}})
  expect(f.state().pending).toHaveLength(1)
  expect(f.state().inbox.map(i => i.id)).toEqual([1, 3])
})
