import {expect, test} from 'bun:test'
import {kindOf} from '../src/hc.ts'
import {read} from '../src/js.ts'

function kind(program: string, labels = {}, status = {}) {
  const terminal = read(JSON.stringify({foreground: {argv: [program]}, labels, status}))
  if (!terminal.ok) throw Error(terminal.msg)
  return kindOf(terminal.v)
}

test('recognize Windows agents even when the client runs on another OS', () => {
  expect(kind('C:\\Program Files\\Tools\\CODEX.EXE')).toBe('codex')
  expect(kind('\\\\host\\share\\Claude.exe')).toBe('claude')
  expect(kind('opencode.cmd')).toBe('opencode')
  expect(kind('/opt/homebrew/bin/claude')).toBe('claude')
  expect(kind('/usr/bin/CODEX')).toBe('')
})

test('a shell after exit does not inherit a stale agent label', () => {
  for (const shell of ['powershell.exe', 'C:\\Windows\\System32\\cmd.exe', 'pwsh.exe', '-zsh']) {
    expect(kind(shell, {'reflex.kind': 'claude'})).toBe('')
  }
  expect(kind('pwsh.exe', {}, {app:'codex-cli'})).toBe('codex')
})
