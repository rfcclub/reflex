import {expect, test} from 'bun:test'
import {step} from '../src/core.ts'
import {emptyState, type Item} from '../src/model.ts'

const panes = ['t7', 'mini/t7', 'studio/t7']
const inbox: Item[] = panes.map((pane, index) => ({
  pane, id: index + 1, kind: 'ask', agent: 'claude', title: 'Continue?', body: '', at: 0,
  opts: [{key: '1', label: 'Yes', action: {type: 'press', pane, key: 'enter'}}],
}))
const start = {...emptyState(50), next: 4, inbox}

for (const card of inbox) {
  test('only the selected card dispatches once at its deadline: ' + card.pane, () => {
    const answer = step(start, {m: 'answer', item: card.id, key: '1'})
    expect(answer.run).toEqual([])
    expect(answer.state.pending).toHaveLength(1)
    const early = step(answer.state, {m: 'tick', now: 49})
    expect(early.run).toEqual([])
    const due = step(early.state, {m: 'tick', now: 50})
    expect(due.run).toHaveLength(1)
    expect(due.run[0]!.item).toBe(card.id)
    expect(due.run[0]!.action).toEqual({type: 'press', pane: card.pane, key: 'enter'})
    expect(due.state.inbox).toEqual(inbox.filter(i => i.id !== card.id))
    expect(step(due.state, {m: 'tick', now: 51}).run).toEqual([])
  })
}

test('undo on one Mac preserves the other Mac dispatch and the local card', () => {
  const first = step(start, {m: 'answer', item: 2, key: '1'})
  const second = step(first.state, {m: 'answer', item: 3, key: '1'})
  const undo = step(second.state, {m: 'cancel', id: first.state.pending[0]!.id})
  const due = step(undo.state, {m: 'tick', now: 50})
  expect(due.run.map(d => d.action)).toEqual([{type: 'press', pane: 'studio/t7', key: 'enter'}])
  expect(due.state.inbox.map(i => i.id)).toEqual([1, 2])
})

test('unknown item and invalid key never enqueue a different card', () => {
  for (const [item, key] of [[99, '1'], [2, '?']] as const) {
    const answer = step(start, {m: 'answer', item, key})
    expect(answer.state).toEqual(start)
    expect(answer.run).toEqual([])
  }
})
