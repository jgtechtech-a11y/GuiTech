# Manutenção corretiva controlada — Gui_Tech v0.25.19

## 1. Referência

- **Versão:** 0.25.19 (`<Version>0.25.19</Version>` no `GuiTech.csproj`)
- **Commit de referência:** `41d441b3d751667e3d915c0a506954de36fdb9cf` (`41d441b`)
- **Tag:** `v0.25.19` aponta para esse commit (`git describe` = `v0.25.19`)
- **Repositório:** `https://github.com/jgtechtech-a11y/GuiTech.git`

## 2. Branch utilizada

- ETAPA 1: trabalho iniciado em `main`, sem commits.
- Antes da ETAPA 3 foi criada **`maintenance/v0.25.19-corrections`** com `git switch -c`, preservando integralmente as alterações locais.
- A referência da **`main` continua em `41d441b`**, sem commits, pushes ou merges.

## 3. Estado inicial do Git

- `git status`: **working tree clean**, `main` em dia com `origin/main`.
- Não havia modificações locais preexistentes; nada foi sobrescrito ou descartado.
- Nenhuma operação destrutiva (`checkout`, `reset`, `clean`, `stash`) foi executada.

## 4. Problemas confirmados × descartados (ETAPA 1)

| # | Item | Situação | Evidência |
|---|------|----------|-----------|
| 1 | CHKDSK `C::` | **Confirmado** | `FixedDrives()` devolvia `"C:"` e `ScriptChkdsk` somava outro `":"` (`SystemRepair.cs`) |
| 2 | Processos encerrados sem revalidar identidade | **Confirmado** | `CloseApps` reenumerava por nome, sem sessão/PID/caminho (`Optimizer.cs`) |
| 3 | Desfazer do Debloat sem estado original e sem relatar falhas | **Confirmado** | `UndoOps` gravava padrões fixos e engolia exceções; UI sempre anunciava sucesso |
| 4 | Reparse points na limpeza | **Confirmado na rotina de pastas vazias** | `Directory.GetDirectories(..., AllDirectories)` seguia junctions. **Descartado na enumeração de arquivos**, que já usa `AttributesToSkip = ReparsePoint` (comprovado por teste com junction) |
| 5 | Cancelamento abrupto de SFC/DISM/CHKDSK | **Confirmado** | `p.Kill(true)` imediato no cancelamento |
| 6 | Instalação winget considerada concluída pelo ExitCode | **Confirmado** | `0 → "Instalado."` sem conferir o pacote |
| 7 | Espera fixa de 400 ms ao abrir o Setup | **Confirmado** | `Process.Start` + `Task.Delay(400)` + `Shutdown`, sem confirmar inicialização |

## 5. Arquivos modificados

Código:
- `SystemRepair.cs` — normalização da unidade, cancelamento com Ctrl+C e `ForcedStop`.
- `MainWindow.Maintenance.cs` — título do CHKDSK normalizado e log de cancelamento honesto.
- `Optimizer.cs` — `ProcessTarget` (PID + início + executável + sessão), captura na listagem e revalidação antes de fechar.
- `Debloat.cs` — captura do estado original antes de aplicar; `DebloatUndoResult` (exato/padrão + erro); falhas parciais agregadas.
- `DebloatBackup.cs` **(novo)** — snapshots do Registro (chave/valor/tipo/conteúdo) persistidos em `%APPDATA%\GuiTech\debloat-backup.json`, com restauração exata.
- `MainWindow.Debloat.cs` — mensagens diferenciando restauração exata, padrão sem snapshot e falhas.
- `SystemCleaner.cs` — `EmptyDirectories()` sem seguir reparse points e com contenção na raiz.
- `AppInstaller.cs` — `InstallResult` (Confirmed/Failed/Inconclusive) e confirmação via `winget list --id … -e`.
- `MainWindow.Apps.cs`, `MainWindow.Maker.cs` — tratamento dos três estados.
- `MainWindow.Update.cs` — inicialização do Setup confirmada (sem atraso arbitrário); app não fecha se o instalador sair precocemente.

Código (ETAPA 3):
- `GpuFan.cs` — rollback dos valores anteriores com confirmação por leitura de volta (`RollbackLocked`), mensagem separada para falha de aplicação × falha de rollback; `ValuesMatch` testável.
- `OcProfileStore.cs` — `Validate` (campo ausente × valor inválido × válido) e `OutOfRangeReason` (limites da placa).
- `MainWindow.Oc.cs` — validação antes do clamp; aplicação automática recusada quando inválida ou fora da faixa, com o motivo na tela.
- `DriverManager.cs` — `BackupIntegrity` (Complete/Incomplete/Invalid/Inconclusive), problemas estruturais (INF vazio, sem `[Version]`), manifesto com lista de arquivos e tamanhos, e falha real quando o `pnputil` retorna erro.
- `MainWindow.Driver.cs` — restauração bloqueada para backup incompleto e ressalva explícita para inconclusivo.
- `CrashHistory.cs` — filtros `IsGpuResetEvent` e `IsHardwareErrorEvent` por provedor, EventID e nível; `RawEvent` passa a carregar o nível.
- `PcScore.cs` — cobertura (`MeasuredGroups`, `HasEnoughData`, `CoverageText`), área Sistema só com dados medidos, veredito "Avaliação inconclusiva".
- `PcCheck.cs` — `systemDataKnown` marcado apenas quando uma leitura de sistema realmente ocorreu.
- `MainWindow.Health.cs` — sem nota numérica quando inconclusivo; histórico não recebe avaliação inconclusiva.

Testes novos (ETAPA 1):
- `GuiTech.Tests/SystemRepairTests.cs`, `OptimizerTests.cs`, `DebloatBackupTests.cs`, `SystemCleanerTests.cs`, `AppInstallerTests.cs`.

Código (ETAPA 5 — auditoria do diff):
- `DriverManager.cs` — `HasFileList` na inspeção: `Complete` exige pacotes declarados **e** lista de arquivos; manifesto sem lista fica `Inconclusive` e o título deixa de dizer "pronto para restaurar" nesse caso.
- `PcCheck.cs` — `CrashDataKnown`: falha ao ler o histórico (`crashes.Error != null`) não marca a área Sistema como medida.
- `SystemRepair.cs` — `StopGracefully` executado com `await Task.Run(...)`: a espera do cancelamento não congela a interface; sequência Ctrl+C → fallback e `ForcedStop` preservados.
- `WeeklyCheckup.cs` — log passa a usar `score.Headline`, que cobre avaliação normal e inconclusiva.

Testes novos (ETAPA 3):
- `GuiTech.Tests/GpuFanTests.cs`, `OcProfileValidationTests.cs`, `CrashHistoryFilterTests.cs`.
- `GuiTech.Tests/DriverBackupTests.cs` — 6 casos novos de integridade; fixtures passaram a usar INF com `[Version]` (estrutura real de driver).
- `GuiTech.Tests/PcScoreTests.cs` — casos de cobertura/inconclusão.

Testes novos (ETAPA 5):
- `GuiTech.Tests/PcCheckDataTests.cs` — leitura de travamentos com sucesso, com erro e ausente.
- `GuiTech.Tests/DriverBackupTests.cs` — manifesto sem lista de arquivos fica inconclusivo.

**Nenhum arquivo XAML foi alterado.**

## 6. Descrição objetiva de cada correção

1. **CHKDSK:** `NormalizeDrive()` produz `"C:"` a partir de `C`, `C:`, `C:\`; script e título usam a mesma forma.
2. **Processos:** a listagem guarda a identidade de cada processo; o fechamento só age em processos cuja identidade (PID, hora de início, executável, sessão) continua igual, ignorando processos substituídos, de outras sessões e protegidos.
3. **Debloat:** antes de aplicar, o estado original de cada valor é capturado (somente leitura) e persistido. O desfazer restaura existência/tipo/conteúdo originais, inclusive a inexistência da chave (removendo-a apenas se ficou vazia). Sem snapshot (ajustes antigos), cai no comportamento anterior **informando** que voltou ao padrão, não ao original. Falhas parciais aparecem na mensagem.
4. **Limpeza:** pastas vazias são enumeradas com `AttributesToSkip = ReparsePoint`, ignorando diretórios que sejam reparse points e qualquer caminho fora da raiz. Escopo de limpeza inalterado.
5. **Cancelamento:** primeiro Ctrl+C no console da ferramenta com espera de até 10 s; só então encerramento da árvore. `RepairResult.ForcedStop` registra se foi preciso forçar, e o log diferencia os dois casos.
6. **Winget:** após saída sem erro, o pacote é procurado pelo identificador exato; confirmado só quando aparece. Ausência após consulta bem-sucedida = falha; impossibilidade de consultar = inconclusivo.
7. **Atualização:** usa o `Process` retornado, detecta saída precoce e só fecha o app com o instalador vivo. Validação SHA-256 intacta.

## 7. Testes executados

- Após a ETAPA 1: **217 aprovados** (185 → +32).
- Após a ETAPA 3: **253 aprovados, 0 falhas, 0 ignorados** — 36 casos a mais que a referência da ETAPA 1.
- Após a ETAPA 5 (suíte completa final): **257 aprovados, 0 falhas, 0 ignorados** (+4: manifesto sem lista de arquivos, e leitura de travamentos com sucesso/erro/ausente).
- Compilação a cada correção: **0 avisos e 0 erros**.
- Testes isolados em `%TEMP%` e no próprio processo de teste; **nenhuma** limpeza real, alteração de Registro, debloat, overclock, ventoinha, driver ou manutenção do Windows foi executada.
- O teste com junction comprova que arquivos fora da raiz não entram na medição nem na lista de pastas vazias.

## 8. Compilação

- `dotnet build GuiTech.csproj -c Debug`: **sucesso, 0 avisos, 0 erros**.

## 9. ETAPA 3 — correções implementadas (autorizadas)

1. **GpuFan.cs** — quando a leitura de volta falha ou diverge, os valores anteriores são regravados (`Requested=1`, sem reset de fábrica) e a restauração só é declarada se a nova leitura confirmar. A mensagem separa falha de aplicação e falha de rollback, sem esconder a original. Sucesso segue inalterado.
2. **OcProfileStore.cs / MainWindow.Oc.cs** — validação antes de qualquer clamp: campo ausente (nome/clock não gravados), valor inválido (negativo, absurdo, energia fora do plausível) e faixa da placa. Aplicação automática é recusada com o motivo; perfis válidos e o formato persistido continuam iguais (nada foi apagado).
3. **DriverManager.cs** — `pnputil` com erro = falha, nunca sucesso. O backup é conferido estruturalmente (INF não vazio e com `[Version]`) e o manifesto passa a listar todos os arquivos com tamanhos, permitindo detectar ausência/alteração depois. Classificação: completo, incompleto, inválido, inconclusivo. Restauração de backup incompleto é bloqueada; inconclusivo exige confirmação com ressalva. Backups antigos continuam legíveis (sem lista de arquivos ficam "inconclusivos", não "completos").
4. **CrashHistory.cs** — incluídos: `Display 4101`, `nvlddmkm 13/153`, `amdkmdag 4101` (TDR) e `amdkmdag` em Critical/Error; excluídos: `amdkmdag` Information/Verbose (inicialização, PnP, telemetria), que inflavam a contagem. WHEA conta só Critical/Error/Warning. Filtros extraídos para funções puras com testes de eventos relevantes e irrelevantes.
5. **PcScore.cs** — ausência de dados não gera mais 100/"Excelente": a área Sistema só entra com leitura real, a nota usa apenas áreas medidas (sem penalizar as não medidas) e, com menos de 2 áreas, o resultado é "Avaliação inconclusiva" com a cobertura exibida. Histórico não guarda avaliação inconclusiva. Penalização de cache inalterada.

### Pendências restantes

- Nenhuma correção conhecida ficou de fora. O que permanece são os riscos residuais abaixo.

## 9A. ETAPA 5 — quatro correções da auditoria do diff

1. **P1 — backups antigos:** a classificação exigia apenas pacotes declarados. Agora `Complete` exige `DeclaredPackages != null`, `HasFileList == true` e `Problems.Count == 0`. Manifesto sem lista de arquivos (backups antigos) fica `Inconclusive`, com título "restauração com ressalvas" — nunca "íntegro" nem "pronto para restaurar". Nenhum backup antigo foi apagado ou modificado.
2. **P2 — leitura de travamentos:** `systemDataKnown` só é marcado quando `crashes.Error == null`; falha de leitura não vira "nenhum travamento" nem área medida.
3. **P3 — cancelamento:** a espera do Ctrl+C e o encerramento de fallback rodam em `Task.Run`, sem congelar a janela; `ForcedStop` continua registrado e cancelamento gracioso não é declarado quando há encerramento forçado.
4. **P4 — nota no log semanal:** `score.Headline` substitui a montagem manual, evitando "0/100" quando a avaliação é inconclusiva. A lógica da pontuação não mudou.

## 10. Riscos residuais

- O cancelamento por Ctrl+C não foi exercitado contra SFC/DISM/CHKDSK reais (propositalmente, para não rodar manutenção no PC); se a ferramenta ignorar a interrupção, o fallback continua sendo encerrar, com isso registrado.
- A restauração exata do Debloat só existe para ajustes aplicados depois desta correção; ajustes antigos continuam voltando ao padrão, com aviso explícito.
- A confirmação do winget depende da saída do `winget list`; indisponibilidade do winget resulta em "inconclusivo", nunca em sucesso fingido.
- Se o instalador de atualização terminar sozinho em menos de 3 s, o app não fecha e mostra o código — comportamento conservador.
- O tipo de Registro fora do catálogo (DWORD/QWORD/String/ExpandString/MultiString/Binary) não é regravado: o desfazer avisa em vez de adivinhar.
- O rollback da GPU e a validação de perfis não foram exercitados contra o driver AMD real (propositalmente, para não mexer no hardware): a lógica de conferência está coberta por testes, mas o comportamento do driver só será comprovado em uso controlado.
- Eventos AMD em Critical/Error são tratados como falha de driver mesmo quando não são TDR; a escolha evita contar informativos, mas pode incluir erros de outra natureza (documentado no código).
- Backups feitos antes desta versão não têm lista de arquivos no manifesto: são classificados como "inconclusivos" (podem ser restaurados com ressalva), não como completos.
- A cobertura da nota considera 2 ou mais áreas medidas como suficiente; com menos, o app informa inconclusão em vez de estimar.

## 11. Interface e funcionalidades preservadas

- Nenhum XAML, cor, fonte, ícone, tamanho, espaçamento ou organização visual foi alterado.
- Nenhuma funcionalidade removida; nenhuma biblioteca trocada; nenhuma refatoração ampla.
- As mudanças de texto são apenas mensagens de status/resultado, necessárias para não anunciar sucesso falso.

## 12. Sem commit, push ou publicação

- Nenhum commit, push, tag ou release foi criado. As alterações estão apenas na working tree.

## 13. Branch principal intacta

- `main` não foi alterada no remoto; o HEAD local continua `41d441b` com as modificações por commitar.
