// Only run against fixtures created by smoke.ps1. Never target a user's pane.
import {CoreStreamClient, HC_STDIO} from '../../../daemon/src/core-stream.ts'
import {listAgents} from '../../../daemon/src/hc.ts'
import assert from 'node:assert/strict'

const session = process.env.HC_SESSION ?? ''
assert.match(session, /^rxprobe[0-9a-f]{10}$/)
const panes = process.argv.slice(2)
assert.ok(panes.length > 0)
const inventory = await listAgents(HC_STDIO, process.env.USERPROFILE ?? '')
if (!inventory.ok) throw Error(inventory.msg)
assert.deepEqual(inventory.v.agents.map(a => a.pane).sort(), [...panes].sort())

const client = new CoreStreamClient(HC_STDIO, process.env.USERPROFILE ?? '')
try {
  for (const pane of panes) {
    const marker = 'reflex' + crypto.randomUUID().replaceAll('-', '').slice(0, 10)
    const stream = await client.attach(pane, 100, 30)
    let screen = ''
    stream.start({onData: bytes => { screen += new TextDecoder().decode(bytes) }, onClose: () => {}})
    stream.resize(101, 31)
    assert.ok(stream.write(marker + '\r'))
    for (let i = 0; i < 80 && !screen.includes(marker); ++i) await Bun.sleep(100)
    assert.ok(screen.includes(marker), 'input echo missing on ' + pane)
    stream.close()
    const observer = await client.attach(pane, 80, 24, {observe:true})
    let repaint = ''
    observer.start({onData: bytes => { repaint += new TextDecoder().decode(bytes) }, onClose: () => {}})
    for (let i = 0; i < 50 && !repaint.includes(marker); ++i) await Bun.sleep(100)
    observer.close()
    assert.ok(repaint.includes(marker), 'reattach failed on ' + pane)
    console.log('PASS framed attach, input, resize request and observer repaint:', pane)
  }
} finally { client.close() }
