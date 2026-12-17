import {expect, test} from 'bun:test'
import {readyLine} from '../src/main.ts'

const fixture = {
  bind: '127.0.0.1', port: 0, token: 'synthetic-value-not-to-be-printed', shown: false,
  sock: 'fixture', core: 'hc:stdio', backend: 'core', harness: 'claude', data: 'synthetic',
} as Parameters<typeof readyLine>[0]

test('ready receipt reports the already-bound port, not the ephemeral port request', () => {
  const line = readyLine(fixture, 30123)
  expect(JSON.parse(line).ready).toMatchObject({
    url: 'http://127.0.0.1:30123', port: 30123, token: '(from REFLEX_TOKEN)',
  })
  expect(line).not.toContain(fixture.token)
})

test('fixed-port bearer startup keeps its existing ready shape', () => {
  const line = readyLine({...fixture, port: 47823}, 47823)
  expect(JSON.parse(line).ready).toMatchObject({
    url: 'http://127.0.0.1:47823', port: 47823, token: '(from REFLEX_TOKEN)',
  })
  expect(line).not.toContain(fixture.token)
})
