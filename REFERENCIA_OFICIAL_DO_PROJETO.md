# Referência Oficial do Projeto GuiTech

Documento registrado na publicação da **v0.25.19.18** (26/12/2026). Ele é a fonte única de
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
| Versão atual de referência | **v0.25.19.18** |
| Tag oficial | `v0.25.19.18` |
| Commit da versão publicada | `84620a5a9ce7c2a570899f0492e77edb46c6815f` |
| Executável principal (distribuição) | `C:\Users\Guilherme\Documents\Projeto Padrão\GuiTech-dist\GuiTech.exe` |
| Instalador oficial | `C:\Users\Guilherme\Documents\Projeto Padrão\GuiTech-dist\GuiTech-Setup-0.25.19.18.exe` |
| Atalhos (Desktop público e Menu Iniciar) | apontam para o executável da distribuição acima |
| ProductVersion verificada | `0.25.19.18` (exe e instalador da Release) |
| Release | https://github.com/jgtechtech-a11y/GuiTech/releases/tag/v0.25.19.18 |
| Data da última atualização deste documento | 26/12/2026 |

## SHA-256 dos artefatos oficiais da v0.25.19.18

| Arquivo | SHA-256 |
|---|---|
| `GuiTech-Setup-0.25.19.18.exe` | `05c906411d45ecee73f52d7490b6294d2e4755b273875009b8bd47f7e1a73053` |
| `GuiTech.exe` | `b9c4bb6b7c9a9b27bc7b1e54ae046acf4a26cff6361e75862bbea92aec429cf8` |
| `GuiTech.zip` | `f7e6ede47ad32ac3e0d21651471856936491e4383780c131dbaf3b309c0b32a5` |

Conferidos contra os digests publicados na Release e contra o `SHA256SUMS.txt` em
26/12/2026.

## Histórico de versões de referência

- **v0.25.19.18** (26/12/2026): RAM Optimizer — consumo real dos itens de inicialização
  (cruzamento com os processos em execução vira categoria A no Equilibrado) e feedback
  explícito de "nada foi aplicado". Commit `84620a5a9ce7c2a570899f0492e77edb46c6815f`.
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
