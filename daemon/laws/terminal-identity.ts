// Presence in the agent list is independent of transport connectivity.
// Model recognized shells and otherwise unknown foreground programs.
import {bool, fun, oneOf} from 'gdp-wired'
import {kindOf} from '../src/hc.ts'
import {read} from '../src/js.ts'
import type {Entry} from './kit.ts'

const visibility = (keepStale = false) =>
  fun('terminal identity')
    .inputs({platform: oneOf('pwsh', 'powershell', 'cmd', 'zsh'), shell: bool, label: bool, reported: bool})
    .returns(({shell, label, reported}) => ({
      visible: reported.or(keepStale ? label : label.and(shell.not())),
    }))

const model = visibility()
const cleared = (m: typeof model) =>
  m.law('shell_drops_stale_label',
    ({shell, reported}) => [shell, reported.not()],
    ({visible}) => visible.not())

const held = () => model.compare(({platform, shell, label, reported}) => {
  const executable = platform === 'zsh' ? '/bin/zsh' : 'C:\\Tools\\' + platform + '.exe'
  const t = read(JSON.stringify({
    foreground: {argv: [shell ? executable : 'unknown-tool']},
    labels: label ? {'reflex.kind': 'claude'} : {},
    status: reported ? {app: 'codex-cli'} : {},
  }))
  if (!t.ok) throw Error(t.msg)
  return {visible: kindOf(t.v) !== ''}
})

export const entries: Entry[] = [{
  area: 'terminal identity',
  decisions: [
    cleared(model),
    model.law('reported_agent_visible', ({reported}) => [reported], ({visible}) => visible),
    model.law('label_identifies_non_shell', ({shell, label}) => [shell.not(), label], ({visible}) => visible),
  ],
  broken: [{what: 'keep a stale agent label after return to shell', decision: cleared(visibility(true))}],
  held: [{against: 'hc.kindOf on Windows and Mac foreground programs', run: held, exhaustive: true}],
}]
