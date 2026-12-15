# Referência Oficial do Projeto GuiTech

Documento registrado na publicação da **v0.25.19.16** (15/12/2026). Ele é a fonte única de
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
| Versão atual de referência | **v0.25.19.16** |
| Tag oficial | `v0.25.19.16` |
| Commit da versão publicada | `36522acb59bb32efe74d17c7586f5ce5cf0ba9b0` |
| Executável principal (distribuição) | `C:\Users\Guilherme\Documents\Projeto Padrão\GuiTech-dist\GuiTech.exe` |
| Instalador oficial | `C:\Users\Guilherme\Documents\Projeto Padrão\GuiTech-dist\GuiTech-Setup-0.25.19.16.exe` |
| Atalhos (Desktop público e Menu Iniciar) | apontam para o executável da distribuição acima |
| ProductVersion verificada | `0.25.19.16` (exe e instalador da Release) |
| Release | https://github.com/jgtechtech-a11y/GuiTech/releases/tag/v0.25.19.16 |
| Data da última atualização deste documento | 15/12/2026 |

## SHA-256 dos artefatos oficiais da v0.25.19.16

| Arquivo | SHA-256 |
|---|---|
| `GuiTech-Setup-0.25.19.16.exe` | `3d0c51d0e37a918d4a3be261412d36149b92ca55b28611d95dd0838fee212f8f` |
| `GuiTech.exe` | `45aa31f97628338872d9a0d16a4bcb39fb6f01c1efdd83c336496ea47e2410be` |
| `GuiTech.zip` | `1e11b284ccb83d58d273ebf95357d7f5921f47decf30929243d8c1554230c29a` |

Conferidos contra os digests publicados na Release e contra o `SHA256SUMS.txt` em
15/12/2026.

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
