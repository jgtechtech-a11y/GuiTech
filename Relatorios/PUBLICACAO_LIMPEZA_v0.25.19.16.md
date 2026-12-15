# Publicação e Limpeza — GuiTech v0.25.19.16

Relatório da execução final de publicação (15/12/2026), gerado após a conferência D12.1.

## A. Publicação

- Commit de código: `36522acb59bb32efe74d17c7586f5ce5cf0ba9b0` — *"Release v0.25.19.16 - RAM Optimizer and maintenance improvements"* (49 arquivos, +3125/−259; `release-notes.md` obsoleto ficou fora do commit, preservado localmente untracked).
- Branch: `main` (push confirmado: HEAD local = `origin/main` = `36522ac…`).
- Tag: `v0.25.19.16` → `36522ac…`, enviada a `origin`.
- Release: https://github.com/jgtechtech-a11y/GuiTech/releases/tag/v0.25.19.16
- Workflow oficial `publicar.yml` run `49669546961`: **concluído com sucesso** (testes, publish em pasta, instalador Inno, arquivo único, pacote SHA-256, criação da Release). Notas da versão a partir de `NOVIDADES.md`.
- Nenhuma Release anterior foi editada ou excluída.

## B. Integridade

- Instalador oficial baixado e conferido: `ProductVersion=0.25.19.16`; SHA-256 `3d0c51d0…ee212f8f` idêntico ao digest do GitHub e ao `SHA256SUMS.txt` publicado.
- `GuiTech.exe` da Release: SHA-256 `45aa31f9…2410be`; `GuiTech.zip`: `1e11b284…0c29a` — ambos conferidos.
- Atualizador: versão interna do instalador (`0.25.19.16`) é igual à da tag — a validação de `UpdateInstaller` passa; builds `.15` reconhecerão a `.16` como atualização.

## C. Distribuição local

- Caminho oficial: `C:\Users\Guilherme\Documents\Projeto Padrão\GuiTech-dist`
- Atualizada **somente com os artefatos oficiais da Release** (hashes conferidos após a cópia):
  `GuiTech-Setup-0.25.19.16.exe`, `GuiTech.exe` (ProductVersion `0.25.19.16`), `GuiTech.zip`, `SHA256SUMS.txt`, `LEIA-ME.txt` e `LICENSE` (extraídos do zip oficial).
- Arquivo do usuário `Ideias.txt` preservado na pasta (sem relação com a distribuição).
- A pasta antiga `GuiTech\` (build em pasta da `.14`, desta máquina) e o instalador `.14` foram removidos na atualização — ver E.

## D. Referência futura

- `C:\Users\Guilherme\Documents\Projeto Padrão\GuiTech\REFERENCIA_OFICIAL_DO_PROJETO.md`
- Regra registrada: toda atualização futura parte do projeto-fonte oficial (`…\Projeto Padrão\GuiTech`, branch `main`, conferindo o Git antes de editar); `GuiTech-dist` é exclusivamente a distribuição atualizada, nunca fonte de desenvolvimento. Nenhuma pasta antiga ou cópia de teste é fonte oficial sem validação explícita.
- Atalhos do Desktop público e do Menu Iniciar (`Gui_Tech.lnk`) foram reapontados (com elevação UAC aprovada pelo usuário) para `GuiTech-dist\GuiTech.exe` (`.16`), confirmado por releitura dos `.lnk`. A instalação anterior em `C:\Program Files\GuiTech` (`.15`) permanece instalada no disco — não foi removida; para aposentá-la, basta rodar o setup `.16` ou desinstalar pelo Windows.

## E. Limpeza

Inventário em Desktop, Downloads, Documentos e `Projeto Padrão` (pastas, instaladores, zips, builds). **16 itens excluídos, ≈ 6.083 MB liberados:**

| Item | Tamanho | Justificativa |
|---|---|---|
| `Desktop\GuiTech-Setup-0.25.19.3.exe` | 57,8 MB | instalador antigo substituído pela `.16` |
| `Downloads\GuiTech-Setup-0.25.19.5.exe` | 57,8 MB | idem |
| `Downloads\GuiTech-Setup-0.25.19.8.exe` | 57,8 MB | idem |
| `Projeto Padrão\dist\GuiTech-v0.25.19-candidate` | 1.031,9 MB | distribuição local antiga (`.19`), substituída |
| `Projeto Padrão\dist\GuiTech-v0.25.19.1` | 743,5 MB | distribuição local antiga publicada |
| `Projeto Padrão\dist\GuiTech-v0.25.19.2` | 743,5 MB | idem |
| `Projeto Padrão\dist\GuiTech-v0.25.19.3` | 743,5 MB | idem |
| `Projeto Padrão\dist\GuiTech-v0.25.19.4` | 743,5 MB | idem |
| `Projeto Padrão\GuiTech-dist-teste` | 204,9 MB | cópia de teste antiga (`.19.4`), regenerável |
| `GuiTech\bin\Debug\net8.0-windows10.0.19041.0` | 134,3 MB | build antigo regenerável (TFM anterior) |
| `GuiTech\bin\Release\net8.0-windows` | 332,5 MB | idem |
| `GuiTech\bin\Release\net8.0-windows10.0.19041.0` | 227,3 MB | idem |
| `GuiTech\bin\Release\net10.0-windows10.0.19041.0\win-x64` | 205,1 MB | intermediário de publish da `.14`, regenerável |
| `GuiTech-dist\GuiTech-Setup-0.25.19.14.exe` | 57,8 MB | substituído pelo instalador `.16` na atualização da distribuição |
| `GuiTech-dist\GuiTech\` (pasta) | 205,1 MB | build em pasta da `.14`, substituído pelos artefatos oficiais |
| `%TEMP%\opencode\GuiTech-v16-assets` | 537,8 MB | cópia temporária de download usada na conferência (oficial já está em `GuiTech-dist`) |

**Preservados por segurança (dúvida ou rastreabilidade):**
- `Projeto Padrão\GuiTech.zip` (423 MB, 06/12) e `Downloads\GuiTech.zip` (252 MB, 13/11): são **zips do repositório com `.git`**, finalidade não comprovada — preservados.
- Worktree `GuiTech-RAM-Optimizer` (branch `feature/ram-optimizer-4-8-16`, com alterações locais não commitadas): preservado intocado; não é fonte oficial (registrado no documento de referência).
- Backups D8/D10/D11 em `%TEMP%\opencode` (manifestos conferidos: 14/37/44 hashes OK) e relatórios das etapas: preservados.
- Instalação em `C:\Program Files\GuiTech` (`.15`): preservada (remoção exigiria desinstalador elevado; atalhos já apontam para a `.16`).
- Builds atuais `bin\Debug`/`bin\Release` (net10.0) da `.16`: preservados.
- **Quarentena:** nenhum item foi movido para quarentena.

## F. Estado final

- Git sincronizado: `main` local = `origin/main` = tag `v0.25.19.16` (commit de código); este relatório e o documento de referência seguem em commit de docs posterior sobre a mesma branch.
- Release `.16` publicada e acessível, com instalador validado (versão interna e SHA-256 conferidos).
- Distribuição local (`GuiTech-dist`) contém somente a `.16` oficial (além do `Ideias.txt` do usuário).
- Backups D8/D10/D11 íntegros; nenhum outro projeto ou arquivo pessoal foi tocado.
- Nenhuma versão antiga continua como referência: fonte oficial única = projeto em `Projeto Padrão\GuiTech`; distribuição única = `GuiTech-dist`.
