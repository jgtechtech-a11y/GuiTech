# Referência Oficial do Projeto GuiTech

Documento registrado na publicação da **v0.25.19.17** (16/12/2026). Ele é a fonte única de
verdade sobre onde ficam o código-fonte e a distribuição atual.

**Toda atualização futura do GuiTech deverá partir do projeto-fonte oficial indicado neste
documento, usando a branch main e conferindo o estado do Git antes de modificar qualquer
arquivo. A pasta GuiTech-dist é exclusivamente a distribuição atualizada, não a fonte de
desenvolvimento.**

Nenhuma pasta antiga ou cópia de testes poderá ser considerada fonte oficial sem validação
explícita.

## Caminhos oficiais

| Item | Valor |
|---|---|
| Projeto-fonte | `C:\Users\Guilherme\Documents\Projeto Padrão\GuiTech` |
| Distribuição oficial instalada/empacotada | `C:\Users\Guilherme\Documents\Projeto Padrão\GuiTech-dist` |
| Repositório oficial | https://github.com/jgtechtech-a11y/GuiTech |
| Branch oficial | `main` |
| Versão atual de referência | **v0.25.19.17** |
| Tag oficial | `v0.25.19.17` |
| Commit da versão publicada | `3759a7573c230206054467c107ed99ef4a0ff4a3` |
| Executável principal (distribuição) | `C:\Users\Guilherme\Documents\Projeto Padrão\GuiTech-dist\GuiTech.exe` |
| Instalador oficial | `C:\Users\Guilherme\Documents\Projeto Padrão\GuiTech-dist\GuiTech-Setup-0.25.19.17.exe` |
| Atalhos (Desktop público e Menu Iniciar) | apontam para o executável da distribuição acima |
| ProductVersion verificada | `0.25.19.17` (exe e instalador da Release) |
| Release | https://github.com/jgtechtech-a11y/GuiTech/releases/tag/v0.25.19.17 |
| Data da última atualização deste documento | 16/12/2026 |

## SHA-256 dos artefatos oficiais da v0.25.19.17

| Arquivo | SHA-256 |
|---|---|
| `GuiTech-Setup-0.25.19.17.exe` | `93eb45b1be388203f0e5a21c77fe3fa255a7af9bf49ada83c5adb2a4f058967e` |
| `GuiTech.exe` | `6fb609baba381fd96d51f64f82b70a673718c896ccf350be74f25484cd3711c3` |
| `GuiTech.zip` | `724733da20785697dd741c4ed79844ea676e7856191092b45d76722048b049a8` |

Conferidos contra os digests publicados na Release e contra o `SHA256SUMS.txt` em
16/12/2026.

## Histórico de versões de referência

- **v0.25.19.17** (16/12/2026): correção dos sensores do overlay congelados na bandeja
  (atualiza ~1×/s com o overlay visível). Commit `3759a7573c230206054467c107ed99ef4a0ff4a3`.
- **v0.25.19.16** (15/12/2026): RAM Optimizer com botão APLICAR OTIMIZAÇÃO + correções
  D8–D12. Commit `36522acb59bb32efe74d17c7586f5ce5cf0ba9b0`.

## Procedimento obrigatório para futuras atualizações

1. Trabalhar **somente** em `C:\Users\Guilherme\Documents\Projeto Padrão\GuiTech`, branch `main`.
2. Antes de modificar qualquer arquivo: conferir branch, HEAD, `git status` e `git diff`;
   criar backup verificável (patch + manifesto SHA-256) do estado inicial.
3. Nunca usar `git reset --hard`, `git checkout -- .` ou `git clean` para descartar trabalho.
4. Testes sempre com fakes/diretórios temporários — nunca alterar Registro, tarefas, cache
   ou plano de energia reais durante a suíte.
5. Versão: o `<Version>` do `GuiTech.csproj` é a fonte local; o CI injeta `-p:Version=<tag>`
   a partir da tag. Manter csproj, tag e `NOVIDADES.md` consistentes **antes** de publicar.
6. Publicação somente via workflow oficial (`.github/workflows/publicar.yml`) disparado pela
   tag `v<versão>`; conferir ProductVersion do exe e do instalador e os SHA-256 na Release.
7. Após publicar, atualizar `GuiTech-dist` **somente com os artefatos oficiais da Release**
   (nunca com build local não validado) e repointar/confirmar os atalhos.
8. `GuiTech-dist` nunca é fonte de desenvolvimento: alterações de código só no projeto-fonte.
9. Pastas antigas (ex.: worktree `GuiTech-RAM-Optimizer`, branch
   `feature/ram-optimizer-4-8-16`) **não** são fonte oficial; só voltam a sê-lo com validação
   explícita registrada aqui.
10. Nenhuma publicação sem aprovação explícita do responsável após o relatório final.
