## Novidades da v0.25.19.20 · Gui_Tech

**Atualização automática corrigida em IPs compartilhados**
- O verificador consultava apenas `api.github.com`, que limita a **60 requisições por hora por IP** — em redes compartilhadas (provedor, VPN, empresa) a API devolvia `403 rate limit exceeded` e o botão **Verificar atualização** dizia "Não consegui verificar agora" mesmo com internet.
- Agora a verificação usa o feed público de releases (`github.com/.../releases.atom`, sem esse limite), mantendo a API como fallback. O download do Setup e do `SHA256SUMS.txt` já vinha de `github.com` e não era afetado.
- 497 testes automáticos passando antes da publicação.

---

## Novidades da v0.25.19.19 · Gui_Tech

**FRAME GENERATION (ANR FG) embutido na aba Gui_Tech JOGOS**
- Pacote oficial **Apex Neural Rendering FG V.B20** embutido no instalador: não baixa nada da internet. Ao selecionar um jogo, o card **FRAME GENERATION (ANR FG)** (no topo do painel, junto com **OPTISCALER · AJUSTES DO MENU**) instala o OptiScaler como `dxgi.dll` (ou `winmm.dll` em jogos só-Vulkan) e o `nvngx_dlssg.dll` do ANR na pasta do jogo, guardando backup dos originais em `OptiScaler\nr_fg_backup`.
- **Ligar / desligar sem perder nada**: o botão alterna entre jogo 100% puro (remove proxy, `OptiScaler.ini` e pasta `OptiScaler`, restaurando os originais) e ANR ativo (reinstala e restaura todos os ajustes guardados no cache do Gui_Tech). Também há a opção de instalar automaticamente ao clicar em **Jogar**, que respeita o estado desligado.
- **Ajustes do `nr_fg.ini` direto na interface**: `max_generated` (até 2× a 6×), `scene_cut`, `path` (`auto`, `coopmat`, `packed`, `dp4a`, `portable`…) e `nits_per_unit` (HDR10/PQ), preservando o resto do arquivo.
- **Ajustes do menu do Insert direto na interface**: upscaler DX11/DX12/Vulkan, entradas DLSS/XeSS/FSR/FidelityFX, `FG Input`, `FG Output`, `Enabled` e limite de FPS gravados no `OptiScaler.ini` da pasta do jogo. Para jogos sem DLSS-G nativo, use `FG Input = upscaler` e `FG Output = dlssg (DLSS-G)`; para jogos com DLSS-G nativo, `nvngxfg` + `auto`.
- Validação real no Days Gone (RX 5600 XT): ~80 fps → ~177–221 fps na mesma cena com tudo no máximo; ciclo ligado → desligado (jogo puro) → religado conferido arquivo por arquivo.
- **Aviso:** somente jogos offline / single-player. Não usar em jogos online com anticheat (EasyAntiCheat, BattlEye): risco de banimento. O efeito vale ao abrir o jogo de novo.

**Por dentro**
- Porte fiel do `install.ps1`/`uninstall.ps1` oficial para C# (`AnrInstaller`), com conferência SHA-256 do zip embutido, detecção de proxy ASCII/UTF-16, verificação de backups antes de restaurar, recusa de OptiScaler de terceiros e aviso de VC++ 2015–2022 x64.
- Texto da licença GPL-3.0 do OptiScaler e `anr\FONTE-OPTISCALER.txt` com o endereço do código-fonte incluídos na instalação.
- 495 testes automáticos passando antes da publicação.

---

## Novidades da v0.25.19.18 · Gui_Tech

**RAM Optimizer · APLICAR OTIMIZAÇÃO funciona no perfil Equilibrado**
- O consumo de memória dos programas de inicialização agora é medido de verdade, cruzando os processos em execução com o executável de cada entrada. Antes, no perfil Equilibrado, tudo caía em "exige confirmação" (ou nada era aplicado) — agora os itens em execução aparecem como categoria A, seguros e reversíveis.
- Feedback honesto do botão: se nada for aplicado, a tela diz "Nada foi aplicado" com o motivo (categoria B não confirmada, cancelamento ou nenhum item habilitado). E se o estado estiver somente leitura, o botão desabilitado mostra o porquê na própria tela.

**Por dentro**
- 472 testes automáticos passando (472/472), incluindo o cruzamento real de consumo sem injeção manual nos testes.

---

## Novidades da v0.25.19.17 · Gui_Tech

**Overlay de jogo com valores ao vivo**
- Com a janela minimizada na bandeja, o overlay mostrava valores congelados de GPU/CPU (ex.: GPU 0% e 6 MHz durante o jogo). Agora os sensores são atualizados cerca de 1×/s enquanto o overlay está visível, então uso, clock, temperatura, VRAM e consumo acompanham a partida em tempo real.

---

## Novidades da v0.25.19.16 · Gui_Tech

**RAM OPTIMIZER · botão APLICAR OTIMIZAÇÃO**
- Novo botão principal na página do RAM Optimizer: analisa a inicialização com o perfil que você escolheu (4 GB Essencial, 8 GB Equilibrado ou 16 GB Desempenho — o recomendado nunca substitui a sua seleção) e mostra o escopo antes de aplicar.
- Cada item é classificado: **A** (seguro e reversível na política do perfil), **B** (exige confirmação específica sua) ou **C** (nunca executado por este fluxo). Se não houver nada seguro para fazer, o programa diz isso em vez de inventar ação.
- Cada alteração grava backup e diário **antes** da escrita, revalida o item na hora e pode ser restaurada depois. Falha, conflito externo e cancelamento são reportados item a item — nada de "sucesso" fingido.
- Nenhum processo é encerrado, nenhum serviço essencial é tocado e o Windows nunca reinicia sozinho: se a reinicialização for necessária, o programa pergunta.

**Correções de segurança e restauração**
- Plano de energia: o "Restaurar originais" só descarta o plano anterior guardado quando a volta foi comprovada de verdade; falha do `powercfg` não apaga mais o backup.
- Limpeza de memória: o resultado do cache de arquivos do sistema agora é conferido em cada etapa — se a restauração do tamanho falhar, o programa avisa em vez de dizer que limpou.
- Revisão semanal: não apaga mais cache, não limpa memória e não remove nada sem você olhar — só verifica e relata. E desligar a revisão semanal agora mostra a verdade se o Windows recusar.
- Arquivos "sem permissão para apagar" (precisam de administrador ou são somente leitura) não são mais descritos como "em uso".
- Jogo adicionado à mão: se salvar falhar, o app desfaz a entrada e mostra o erro em vez de fechar sozinho.

**Stress test e verificação de overclock mais seguros**
- Se o sensor de temperatura parar de responder no meio do teste, o stress (e a verificação de OC) interrompe com o motivo explícito em vez de seguir aquecendo sem corte térmico.
- Ao parar o stress, o programa só anuncia o fim quando todos os trabalhadores terminaram de verdade — e a espera não congela a janela.
- Iluminação OpenRGB: os comandos não se misturam mais quando efeito é parado ou o servidor cai no meio.

**Por dentro**
- 469 testes automáticos passando (469/469) antes da publicação, incluindo cobertura nova para o fluxo do RAM Optimizer, cache de arquivos, plano de energia e encerramento do stress — tudo com fakes e pastas temporárias, sem tocar nas suas configurações.

---

## Novidades da v0.25.19.4 · Gui_Tech

**Botão Verificar atualização corrigido**

- O botão da barra de título voltou a ser um ícone normal: ao clicar, ele não é mais trocado por texto (era o que fazia aparecer uma fileira de quadrados).
- **Já atualizado:** mostra a mensagem "O Gui_Tech já está atualizado" com a versão atual na tela.
- **Versão nova:** baixa o instalador e instala sozinho, sem precisar de outro clique nem abrir o navegador. O progresso aparece no banner da Visão geral.
- O clique ignora o cache de 24 h e consulta a release na hora.

**Versão correta no rodapé**

- O rodapé e a tela de abertura agora mostram a versão completa (ex.: v0.25.19.4), em vez de cortar o último número.

---

## Novidades da v0.25.19.2 · Gui_Tech

**Botão Verificar atualização melhorado**

- Ao clicar em **Verificar atualização**, o programa procura por nova versão automaticamente.
- Se já estiver atualizado: mostra mensagem "Já está na versão mais recente".
- Se houver nova versão: faz o download do instalador e inicia a instalação automaticamente, sem precisar ir ao navegador.

---

## Novidades da v0.25.19.1 · Gui_Tech

**Correção de leitura da GPU no overlay**

- Corrigido o mostrador de uso da placa de vídeo no overlay de jogos, que podia ficar travado em 0% mesmo com o jogo rodando em ultra (ex.: Assassin's Creed Black Flag Resynced).
- A leitura agora procura a GPU pelo tipo de hardware (NVIDIA ou AMD) e aceita nomes variantes do sensor de carga (`GPU Core`, `GPU Load`, `Load`…), em vez de exigir nomes exatos do WMI e do LibreHardwareMonitor.
- Corrige principalmente placas AMD (RX 5000/6000/7000).

**Botão Verificar atualização**

- Novo botão de atualização na barra de título: clique para procurar por novas versões e instalar automaticamente.

---

## Novidades da v0.25.19 · Gui_Tech

**Imagem de fundo (nova página Aparência)**
- Em **Gui_Tech → Aparência** agora dá para usar uma foto ou arte atrás do programa, no estilo "painel de vidro": a imagem aparece atrás de toda a janela e os cartões e o menu ficam translúcidos, sem atrapalhar a leitura.
- **Escolher imagem…** aceita JPG, PNG, BMP e GIF e copia o arquivo para `%APPDATA%\GuiTech` — pode apagar o original depois.
- **Intensidade** ajusta o quanto a imagem aparece (de quase imperceptível a bem aparente) e **Desfocar** suaviza a foto atrás do texto. A prévia mostra o resultado antes de sair da página.
- Funciona no tema escuro e no claro; no claro o véu é branco e um pouco mais forte. **Remover imagem** volta ao fundo sólido de sempre, e sem imagem o programa fica exatamente como era.

**Backup e restauração dos drivers**
- Na **Central de drivers**, o cartão **BACKUP E RESTAURAÇÃO DOS DRIVERS** exporta os drivers de terceiros instalados para `Documentos\GuiTech-Drivers\<data>`, com manifesto (`backup-info.json`) e um LEIA-ME explicando como restaurar.
- **Restaurar** instala os pacotes com `pnputil`, mostra o progresso e conta quantos pacotes eram novos; nada é reiniciado sozinho.
- **Conferir backup** (somente leitura) abre uma pasta e diz quantos pacotes `.inf` existem, o tamanho, a data e o computador do backup, avisando se o manifesto não bate com a pasta — sem instalar nada. O botão **Restaurar** mostra essa conferência antes de pedir confirmação.
- Substitui o antigo backup pré-formatação: o backup fica em pasta comum, pode ser copiado para um pendrive e restaurado em outro PC.

**Nota do PC, travamentos e custo de luz**
- O **VERIFICAR PC** agora mostra a **nota do PC** (média das peças), com a nota de cada componente e a variação em relação à última verificação.
- Novo bloco **POR QUE TRAVOU · ÚLTIMOS 30 DIAS**: lista os eventos graves do Windows (tela azul, desligamento inesperado, erro de driver) com o motivo e uma sugestão do que verificar.
- **CUSTO DE LUZ** na Visão geral: estima o gasto em R$ por dia e por mês com CPU e GPU, usando horas de uso por dia e tarifa do kWh editáveis na hora.

**Limitador no overlay**
- O overlay de jogos passou a mostrar o **limitador** (o que está pesando: GPU, CPU, VRAM…) também em placas que não são NVIDIA, usando a mesma classificação de gargalo do programa.

**Por dentro**
- Novas classes `PcScore`, `CrashHistory`, `PowerCost`, `AppearanceRules` e `DriverManager.InspectBackup`.
- 185 testes automáticos (`GuiTech.Tests`) passando antes da publicação.


**Perfis de overclock salvos e aplicação automática ao abrir**
- Agora é possível salvar combinações de clock/memória/energia como perfil com nome, aplicá-las com um clique e escolher um perfil para ser aplicado automaticamente sempre que o Gui_Tech for iniciado (útil para manter seu overclock favorito sem precisar configurar a cada abertura).
- Cada perfil guarda: clock máximo da GPU, clock da memória (VRAM) e limite de energia (%).
- Perfis são armazenados em `%AppData%\GuiTech\settings.json` e compartilhados entre a versão oficial e a de teste (mesmo local de arquivo).
- O botão **Restaurar padrão** continua zerando VRAM e energia; o clock da GPU permanece no valor que o driver aceitar (nesse placa, não consegue reduzir abaixo do máximo exposto).
- Sliders de mouse: a roda do mouse agora rola a página em vez de mudar o valor do slider (PreviewMouseWheel → ScrollViewer), para evitar mudanças acidentais.

**Por dentro**
- Nova classe `OcProfile` e store `OcProfileStore` com regras de nome único, substituição por nome existente e resumo formatado (ex.: "GPU 1820 MHz · VRAM 1828 MHz · energia +16 %").
- 12 testes novos de `Fit`/`Describe` no `Od8TuningTests` e 8 testes novos de perfis no `OcProfileStoreTests` — todos passando (88 testes totais).
- Helper `Od8Tuning.Fit` (clamp) e `Describe` (formata "±X %") reaproveitados sem mudar o driver.
- A chave `--teste` continua criando instância com mutex/canal `.Teste` e título "Gui_Tech · TESTE" para rodar ao lado da oficial sem conflitos.

## Novidades da v0.25.17 · Gui_Tech

**Por dentro**
- O instalador baixado pela atualização agora é apagado de %TEMP% quando sai a versão seguinte - antes, cada atualização deixava ~60 MB para trás.
- O texto do aviso volta ao normal ao tentar de novo depois de uma falha de download.

## Novidades da v0.25.16 · Gui_Tech

**Atualização em um clique**
- Quando aparece a versão nova, o botão **Atualizar agora** baixa o instalador na hora, mostra o progresso e abre o Setup sozinho - sem passar pelo navegador.
- Antes de rodar, o download é conferido com o **SHA-256** publicado junto da versão: se o arquivo não bater, ele é descartado e nada é instalado.
- A instalação roda sem assistente (só com a barra de progresso do instalador) e, no fim, o Gui_Tech reabre sozinho já na versão nova - suas configurações e histórico continuam os mesmos.
- Sobrou o botão **Abrir no navegador** para quem preferir baixar na mão.
- Rodando a versão portátil (o exe solto, sem instalar), o botão abre a página da versão no navegador - assim o programa não instala uma cópia nova sem você pedir.

**Por dentro**
- A release agora publica o **Setup** e o **SHA256SUMS.txt**, além do GuiTech.exe e do zip.
- 64 testes automáticos (`GuiTech.Tests`) rodando antes de cada publicação.

## Novidades da v0.25.15 · Gui_Tech

**Aviso de hardware mais fácil de achar**
- A caixa "Avisar quando a temperatura, o disco ou a bateria pedirem atenção" saiu do card do fim da página e agora fica no card **Saúde do PC**, no topo da Visão geral — visível sem precisar rolar.

**Instalador**
- A página que mostrava o texto do projeto original deu lugar a uma apresentação do Gui_Tech (o que o programa faz) com o resumo da licença MIT; o texto completo continua no LICENSE instalado junto.
- No fim da instalação a opção agora se chama **"Executar o programa agora"**.

**Por dentro**
- Os testes automáticos (`GuiTech.Tests`) agora ficam dentro do repositório e rodam no build do GitHub: uma versão só é publicada se os 48 testes passarem.

## Novidades da v0.25.14 · Gui_Tech

**Avisos automáticos de hardware**
- O Gui_Tech agora fica de olho no PC enquanto está aberto: avisa quando a CPU passa de 90 °C (ou a GPU de 88 °C) por 3 segundos seguidos, quando um disco está crítico, muito quente (60 °C+) ou com muita escrita consumida, e quando a bateria já perdeu mais de 30% da capacidade. Cada aviso aparece uma vez só, com intervalo — nada de enxurrada de notificações. Ligado por padrão; o botão está na Visão geral.

**Relatório com CSV e gráficos**
- Exportar relatório agora tem três formatos: HTML (com gráficos de barras da evolução dos benchmarks), CSV (abre direto no Excel, separador `;`, uma linha por dado — bom para comparar dois PCs) e JSON.
- O arquivo do relatório deixou de se chamar "RESET-EXPLODE-relatorio"; agora é `GuiTech-relatorio-<data>`.

**Comparação com o histórico de benchmarks**
- Novo painel na aba do Gui_Tech BENCH: para cada teste mostra a última medição, a melhor, a média e a variação (%) em relação à anterior. Serve para saber se uma limpeza, um overclock ou um driver novo realmente mudaram alguma coisa.

**Perfis de iluminação salvos**
- No Gui_Tech INTEGRAÇÃO dá para salvar o efeito, a cor, o brilho e a velocidade com um nome e aplicar depois com dois cliques (ou apagar). Ideal para ter "Jogo", "Trabalho" e "Silencioso" prontos.

**Instalador**
- A tela de licença do assistente foi removida (não é preciso aceitar a MIT a cada instalação) e o arquivo LICENSE agora é instalado junto com o programa, como a licença exige.
- Corrigido o erro 740 ao abrir o Gui_Tech no fim da instalação.

**Por dentro**
- 21 testes automáticos novos: avisos de hardware, comparação de benchmarks e o CSV.

## Novidades da v0.25.13 · Gui_Tech

**Aviso de versão nova funcionando de verdade**
- O verificador de atualização agora aponta para o repositório oficial do projeto no GitHub. A partir desta versão, quando sair uma versão mais nova, o aviso aparece dentro do programa com o link de download correto.

## Novidades da v0.25.12 · Gui_Tech

**Abertura com rosto novo**
- Tela de abertura: na primeira abertura (que demora 20-40 segundos: extração do exe e detecção do hardware) aparece uma janelinha com o logo e "Preparando o ambiente...", em vez de nada na tela parecendo que travou. Ela fecha sozinha quando o app abre.

**Aviso de versão nova dentro do programa**
- O Gui_Tech agora descobre sozinho se existe versão mais nova (consulta as Releases do GitHub uma vez por dia, em segundo plano). Se houver, aparece um aviso no topo da Visão geral com botão para baixar. Silencioso quando não há internet. (Funciona a partir do momento em que o projeto tem repositório no GitHub.)

**Por dentro**
- 21 testes automáticos novos (GuiTech.Tests) cobrindo a lógica que não depende de hardware: parsing de versão, formatação de tamanhos, relatório e selos do Verificar PC.
- Todos os avisos de "valor possivelmente nulo" do compilador foram resolvidos — código do benchmark mais vigiado, base em zero.
- Workflow do GitHub atualizado: build no SDK 10 e release automática a cada tag.

## Novidades da v0.25.11 · Gui_Tech

**Migração para .NET 10**
- O programa agora roda no .NET 10 (suporte garantido até novembro de 2028). O .NET 8, que era usado antes, saiu de suporte em 10/11/2026.
- Nenhuma função mudou — é a mesma tela, o mesmo funcionamento. As melhorias do novo runtime (JIT, memória, bibliotecas) vêm de graça.
- Limpeza: pacote que virou parte do próprio .NET 10 foi removido da lista de dependências; verificação de assinatura de drivers atualizada para o padrão novo.

## Novidades da v0.25.10 · Gui_Tech

**Biblioteca de jogos sem capa em tons frios**
- Os cartões de jogos que não têm capa usavam um fundo em azul/violeta/roxo (resto do tema antigo). Agora o fundo é ciano/azul frio, combinando com o tema teal — e a cor continua estável (o mesmo jogo sempre tem a mesma cor).

## Novidades da v0.25.9 · Gui_Tech

**Últimos restos de roxo trocados por teal**
- Ícone do aplicativo (e os logos do menu, do relatório e do atalho) agora em teal, no mesmo tom do programa.
- Overlay de jogos: o gráfico de frametimes estava com o roxo antigo — agora teal.
- Janela do Debloat e tela de resultados com selos em teal.
- Relatório exportado (HTML) com a paleta nova, no tema claro e no escuro.
- Ajuste nos tons dos textos de aviso (toast e overlay), que tinham um fundo ligeramente arroxeado.

## Novidades da v0.25.8 · Gui_Tech

**Ajustes finos de acabamento visual**
- Leitura mais confortável: os textos de descrição ganharam espaçamento entre linhas e limite de largura, para não virar "parede de texto" em telas largas.
- Espaçamentos internos normalizados em uma grade fixa de 4/8 px em todas as telas (antes havia valores fora do padrão, como 9, 7, 5 e 11 px).
- Botão primário e campos de texto com respiro interno levemente maior (mais fáceis de clicar).
- Foco de teclado no campo de senha agora usa a cor de destaque (antes era quase invisível).
- Itens do menu lateral com altura levemente menor (36 px), alinhados à grade.

## Novidades da v0.25.7 · Gui_Tech

**Visual renovado (tema escuro e claro)**
- Cor de destaque nova: teal dessaturado (#4FB3A9) no lugar do roxo, em todo o programa — botões, gráficos, seleção, chips e o overlay de jogos. Os neutros (fundo, cartões, linhas) acompanharam o novo tom.
- Cartões com borda sutil de 1px e cantos de 8px (padrão do Windows 11); botões, chips e campos com cantos de 6px. O respiro interno dos cartões e as margens das páginas seguem uma grade fixa de 8px.
- Botões com transição suave de 120 ms ao passar o mouse e anel de foco visível ao navegar pelo teclado (botões, chips, itens do menu e campos).
- Títulos menores e com a fonte do Windows 11 (Segoe UI Variable Display): título de página 26 → 22, números grandes 34 → 28.
- Botões e títulos de página em caixa normal ("Aplicar selecionados", "Central de drivers") em vez de tudo em MAIÚSCULAS. Siglas continuam maiúsculas (PC, CPU, GPU, SFC, DISM…), assim como os rótulos pequenos de seção e os selos ("CORRIGIDO", "OK").
- Tema claro atualizado junto: mesmo tom teal, ajustado para contraste com fundo branco.
- A versão no rodapé do menu lateral agora é lida do próprio executável (nada de texto fixo).

## Novidades da v0.25.6 · Gui_Tech

**Comparar placas de vídeo (Gui_Tech OC)**
- Novo bloco na aba OC: escolha duas placas do catálogo e veja lado a lado chip, arquitetura, núcleos, clocks, memória (GB, barramento e velocidade), largura de banda, FP32 teórico, consumo e tecnologias. A linha de cada dado destaca a placa que leva.
- A sua placa já vem pré-selecionada de um lado. Larg. de banda e TFLOPS são cálculos das especificações de fábrica (classe da placa), não substituem o benchmark — para FPS real, Gui_Tech BENCH.

**Rota até a internet no teste de rede**
- O diagnóstico de rede agora traça a rota completa até a internet, salto por salto (estilo tracert): endereço e nome de cada roteador no caminho, com latência e perda de cada salto.
- Ajuda a dizer se o problema está na sua rede, no seu provedor ou depois dele.

**Revisão semanal automática (FERRAMENTAS › Inicialização)**
- Interruptor novo ao lado de "Iniciar com o Windows": uma vez por semana (domingo, ~11:00, roda na próxima vez que ligar se o PC estiver desligado) o Gui_Tech faz sozinho o VERIFICAR PC + CORRIGIR — só correções seguras, em silêncio, sem abrir nada na tela.
- O resultado fica em revisao.txt na pasta de configurações (%AppData%\GuiTech).
- Se o Gui_Tech já estiver aberto, a revisão roda dentro dele e aparece como aviso no canto da tela.

**Instalar apps: mais de 30 programas**
- O catálogo pós-formatação passou de 7 para mais de 30 apps do winget: lojas de jogos (Epic, GOG, Ubisoft, Battle.net, EA), navegadores (Firefox, Brave), utilitários (Notepad++, Everything, PowerToys, qBittorrent, CPU-Z, GPU-Z, CrystalDiskInfo), mídia e criação (Spotify, OBS, Audacity, HandBrake, GIMP, Blender), programação (VS Code, Git, Obsidian) e o Visual C++ Redistributable.
- Nada é instalado sem você marcar: os novos vêm desmarcados por padrão.

## Novidades da v0.25.5 · Gui_Tech

**Distribuição em pasta (ZIP), sem o .exe autoextraível**
- O `GuiTech.exe` era um arquivo único que se descompactava sozinho em `%TEMP%\.net\GuiTech\` a cada execução e rodava DLLs de lá. Antivírus leem isso como "dropper" e é uma das principais razões de o programa ser apontado como suspeito em outros PCs.
- Agora o programa é distribuído em pasta (`GuiTech.zip`): extraia e rode o `GuiTech.exe`. Nada é descompactado em `%TEMP%`, e não sobra pasta nenhuma para trás.
- Se preferir levar só um arquivo, a versão em arquivo único continua disponível.

**Instalador (GuiTech-Setup.exe)**
- Agora dá para distribuir um único `.exe` de instalação (60 MB): instala em `C:\Program Files\GuiTech`, cria os atalhos no Menu Iniciar e na Área de Trabalho e aparece em "Aplicativos instalados" para desinstalar.
- Feito com Inno Setup (o mesmo motor de instalador de milhares de programas comerciais), justamente para não usar um autoextraível próprio — que é o formato que antivírus mais estranham.
- O instalador usa a pasta já pronta: nada é extraído em `%TEMP%`. Ele fecha o Gui_Tech sozinho se estiver aberto, e ao desinstalar remove a tarefa de inicialização.

**Debloat sem PowerShell escondido**
- A contagem e a remoção de apps pré-instalados usavam `powershell.exe -ExecutionPolicy Bypass -EncodedCommand <base64>` — a assinatura clássica de script malicioso para qualquer antivírus.
- Agora usa a API de implantação do próprio Windows (`PackageManager`), direto em C#, sem abrir nenhum shell. Também ficou bem mais rápido.

## Novidades da v0.25.4 · Gui_Tech

**Overlay: atalho Ctrl + Insert**
- O atalho global do overlay é agora **Ctrl + Insert** (antes era Insert sozinho): um toque abre, outro toque fecha — inclusive dentro do jogo. O Insert sozinho ficava capturado do sistema inteiro; com Ctrl, o teclado dos outros programas continua normal.

## Novidades da v0.25.3 · Gui_Tech

**Overlay com atalho Insert**
- O atalho global do overlay passou de **Ctrl + Shift + O** para **Insert**: um toque abre, outro toque fecha — inclusive dentro do jogo.
- O aviso na aba Overlay, o LEIA-ME e o README foram atualizados.

## Novidades da v0.25.2 · Gui_Tech

**Stress test de RAM devolve a memória ao parar**
- Antes, ao terminar (ou parar) o teste de RAM, o app continuava segurando a memória que tinha alocado — o Windows seguia mostrando 40/60/80% em uso até o processo fechar.
- Os blocos de teste são arrays grandes (LOH): o .NET liberava os objetos, mas as páginas continuavam na memória de trabalho do processo. Agora, ao parar, o app compacta o LOH e devolve as páginas livres ao Windows. No teste real: de ~6,7 GB para ~40 MB na hora.

## Novidades da v0.25.1 · Gui_Tech

**Correção no Debloat**
- O item **"Tarefas agendadas de telemetria"** mostrava "Aplicado" mesmo com as tarefas ainda ativas. O app consultava as pastas do Agendador com uma barra sobrando no fim do caminho, o que fazia a leitura falhar sempre. Agora o estado é lido de verdade e o DESFAZER funciona.
- Tarefas que não existem neste Windows passam a contar como "nada a fazer" em vez de erro.

## Novidades da v0.25 · Gui_Tech

**Gui_Tech JOGOS · biblioteca com capas**
- A lista de texto virou uma **grade de capas**: cada jogo aparece com a arte que a Steam já baixou no PC (inclusive as capas verticais personalizadas) e o nome/loja embaixo.
- Quando o PC só tem a imagem larga (header) da Steam, o app busca a **capa vertical oficial** no CDN da Steam e guarda em `%LOCALAPPDATA%\GuiTech\capas` — na próxima abertura é instantâneo.
- Epic, GOG, Ubisoft e os jogos adicionados à mão usam o **ícone do .exe**; se não houver arte nenhuma, o cartão ganha um gradiente com as iniciais do jogo (mesma cor sempre).
- Busca e seleção continuam iguais; o painel de perfil do jogo ficou ao lado da grade.

**Gui_Tech DEBLOAT · novo em FERRAMENTAS**
- Nova aba com **30 ajustes** no estilo Win11Debloat: telemetria, sugestões/anúncios, tarefas agendadas de coleta, Copilot, Recall, Click to Do, Widgets, Chat, apps pré-instalados, Otimização de Entrega, drivers pelo Windows Update, barra de tarefas, menu clássico e mais.
- Cada linha mostra **Nível** (recomendado/opcional/avançado), **o que faz**, o **estado atual** ("Aplicado" / "Não aplicado") e um botão **DESFAZER** que volta ao padrão do Windows.
- **MARCAR TODOS / DESMARCAR TODOS**, contador "X de Y aplicados" e aplicação em lote com confirmação. No fim, oferece reiniciar o Explorer para valer na barra de tarefas.
- Botão de **ponto de restauração** antes de mexer e **DESFAZER APLICADOS** para reverter tudo.
- Nada de segurança é tocado: Defender, firewall, UAC e Windows Update continuam iguais. Sem administrador, o app avisa que os ajustes de política/serviço/apps não vão funcionar.

## Novidades da v0.24 · Gui_Tech

**Tema escuro refeito de verdade (só visual, nada de função mudou)**
- O fundo deixou de ser quase-preto puro e passou a ter uma tinta roxa discreta; os cartões agora se destacam **só por serem mais claros**, sem borda de 1 px e sem sombra em cada um. Antes eram 20+ contornos competindo com o conteúdo.
- O texto não é mais branco puro: é um off-white (menos "borrão" em tela escura, principalmente à noite). Títulos e valores continuam com o mesmo peso de antes.
- O roxo principal foi dessaturado: continua sendo a cor da marca, mas sem vibrar sobre o fundo escuro. O botão principal usa texto escuro sobre o roxo (o branco puro sobre roxo ficava pesado e com contraste pior).
- Menu lateral: o item aberto é indicado pela superfície mais clara, sem a pílula roxa nem a faixa na lateral.
- Chips/filtros (1 MIN, 5 MIN, Temperatura…) agora são preenchidos em vez de contornados.
- O mesmo conjunto de cores foi levado para o **aviso flutuante**, o **overlay do jogo** e o **relatório exportado** — nada ficou com a paleta antiga.
- Se você usa o modo claro, ele continua igual: as cores novas do modo escuro são trocadas do mesmo jeito que as antigas.

## Novidades da v0.23.1 · Gui_Tech

**CORRIGIR agora mostra o que mudou**
- A lista do resultado passou a marcar **CORRIGIDO** em cada ponto que o botão realmente mexeu, com o antes → depois medido: "218,5 MB liberados: eram 432,0 MB, agora são 213,5 MB" e "Era 31% de RAM em uso e agora está 28%: 451 MB devolvidos".
- O resumo conta as correções ("7 verificações · 2 corrigida(s) · 2 sugestão(ões)") e o texto do topo muda para "Corrigi 2 ponto(s) agora" — antes a tela repetia a mesma frase de antes e parecia que nada tinha acontecido.
- O que sobrou por estar **em uso por outros programas** deixou de aparecer como "PODE OTIMIZAR": vira OK com o motivo ("206 MB em 58 arquivo(s) abertos por outros programas — o Windows libera sozinho quando eles fecharem"). O app não promete mais o que não pode apagar.
- Pressionar CORRIGIR de novo não repete a mesma bronca: o que já foi corrigido aparece como corrigido, e o que depende de você é listado em "Precisa de você".
- O texto ficou em linhas separadas (aplicado / ficou de fora / precisa de você) em vez de um parágrafo corrido.
- A contagem de "temporários" não conta mais a pasta `%TEMP%\.net`, que é onde o próprio .NET extrai as bibliotecas do app aberto: eram arquivos travados que faziam o número nunca baixar.

## Novidades da v0.23 · Gui_Tech

**VERIFICAR PC / CORRIGIR · refeito**
- O **VERIFICAR PC** agora é só leitura: ele mede e lista, mas **não apaga nem altera nada**. Quem aplica as correções é o botão **CORRIGIR**.
- O **CORRIGIR** passou a relatar tudo o que fez e o que ficou de fora, em vez de terminar escondido: mostra os MB/GB liberados de verdade, os arquivos que estavam em uso e as permissões que faltaram (ex.: lista de memória em espera exige administrador).
- Terminou a sensação de "não terminou": depois de corrigir, a conferência é **rápida** (não roda mais a verificação de disco de 3 minutos) e a barra **não volta para trás**.
- A tela agora diz o que **precisa de você**: drivers, espaço em disco, programas em segundo plano, reinício pendente e reparo do sistema de arquivos.
- As etapas que falhavam sem avisar (espaço em disco, dispositivos, inicialização, segundo plano, reinício pendente) agora aparecem no resultado com o motivo da falha.
- Botões VERIFICAR e CORRIGIR não rodam mais ao mesmo tempo (antes dava para disparar os dois e a lista final ficava imprevisível).

**CENTRAL DE DRIVERS · ATUALIZAR DRIVERS de verdade**
- O relatório agora **confere cada pacote** do Windows Update (download e instalação) e diz quantos drivers foram instalados de verdade, com o código de erro quando algum falha.
- Acabou o **"Instalação concluída" falso**: o Windows Update também devolve *extensões* de aplicativo (no PC de teste, "Canon Extension Driver Update"), que não são driver de dispositivo. Elas ficam de fora e a tela explica o que havia no catálogo.
- Quando não há driver novo, o app diz **"nenhum driver novo para este PC"** em vez de fingir que atualizou.
- **BAIXAR INSTALADOR OFICIAL** (cartão PLACA DE VÍDEO): baixa o `.exe` do seu modelo direto do servidor da AMD/NVIDIA, com barra de progresso, tamanho mostrado antes e cancelamento.
- O arquivo é **conferido pela assinatura digital do fabricante** antes de ser aceito (se a assinatura não for válida, ele é apagado por segurança) e mostra o SHA-256 para conferência.
- **INSTALAR AGORA** roda o instalador oficial já baixado. A caixa "instalação silenciosa" instala sem janelas na AMD/NVIDIA; sem ela, aparece o instalador normal do fabricante.
- Downloads só de servidores oficiais (HTTPS), com checagem de espaço em disco e proteção contra o CDN devolver página de erro no lugar do instalador.
- Versão de vídeo da **AMD** agora é comparada no formato certo (Adrenalin 25.10.45.16 × 26.10.2), lido do próprio AMD Software — antes a comparação misturava formatos e nunca acusava versão nova.
- Faixas de progresso separadas (baixar × instalar) e mensagens de falha de leitura de WMI/registro aparecem na tela em vez de sumirem em silêncio.
- Ponto de restauração, backup e instalação pelo Windows Update pedem administrador de forma explícita, e uma exceção inesperada não fecha mais o aplicativo.

## Novidades da v0.22 · Gui_Tech

**Botão minimizar vai para a bandeja do sistema**
- Agora o botão **minimizar** não deixa o Gui_Tech na barra de tarefas: a janela some e só fica o ícone do Gui_Tech na bandeja, perto do relógio.
- **Clique no ícone** (uma vez) e a janela volta para a frente; clique de novo no botão minimizar, ela volta para a bandeja.
- Para sair de verdade: botão direito no ícone → **Sair**.
- O ícone pode ficar escondido atrás da seta `^` ao lado do relógio. Arraste-o para a barra de tarefas para deixá-lo sempre visível.

## Novidades da v0.21.1 · Gui_Tech

**Iniciar com o Windows · correção**
- O Gui_Tech precisa de administrador, e o Windows 11 não inicia apps elevados pela chave Run de forma confiável: o pedido do UAC aparece no logon e, se não for aceito, o programa não abre.
- Agora a opção cria uma **tarefa agendada no logon com privilégios máximos**. O Gui_Tech abre direto na bandeja, sem pedir confirmação, inclusive em notebook na bateria.
- Quem já tinha a opção ligada: na próxima abertura do Gui_Tech a chave antiga é convertida sozinha. Se o caminho do .exe mudar, o aviso na tela pede para desligar e ligar de novo.
- Se a bandeja do Windows ainda estiver carregando no logon, o ícone é criado de novo sozinho (por até 1 minuto), em vez de o programa ficar sem ícone.

## Novidades da v0.21 · Gui_Tech

**BIBLIOTECA · desempenho por jogo**
- Cada jogo agora tem ajustes de CPU no card DESEMPENHO, além da prioridade do processo.
- **Afinidade de núcleos**: marque em quais núcleos o jogo pode rodar (ou TODOS). Serve para isolar o jogo de programas pesados e para CPUs híbridas (núcleos P e E).
- **Prioridade das threads**: Padrão, Acima (+1) ou Máxima (+2) para as threads do jogo. O Gui_Tech reaplica o ajuste a cada 4 s, porque o jogo cria threads novas enquanto roda.
- Tudo vale apenas enquanto o jogo está aberto: ao fechar, o processo termina e nada fica alterado no Windows. O perfil fica salvo por jogo.
- O PERFIL PARA MAIS FPS agora também coloca as threads em +1.

**OTIMIZA · cache de arquivos do sistema**
- A limpeza de memória agora também esvazia o cache de arquivos do sistema (o "Empty System Working Set" do RAMMap), devolvendo ao Windows a RAM usada como cache de leitura e escrita.
- O resultado mostra "cache de arquivos do sistema limpo". Precisa de administrador (o Gui_Tech já abre assim); sem permissão, o restante da limpeza continua funcionando e o programa avisa que apenas o cache não foi limpo.

## Novidades da v0.20 · Gui_Tech

**VERIFICAR PC · botão CORRIGIR**
- Depois da verificação, o botão CORRIGIR aplica as otimizações seguras de uma vez.
- Limpa temporários e cache (inclusive restos do Windows Update e da entrega de atualizações), devolve a memória em espera e remove entradas de inicialização que apontam para arquivos que não existem mais — com backup, restaurável na página Inicialização.
- Roda a verificação de novo logo depois, para a lista já mostrar o estado corrigido.
- Continua sem tocar em documentos, na Lixeira ou em programas abertos.

**OVERCLOCK · temperatura máxima da GPU**
- Novo seletor de limite de temperatura (60–95 °C) na página Overclock.
- O Gui_Tech monta uma curva de ventoinha de 5 pontos a partir do limite escolhido, aplica pela API oficial de vídeo da AMD (Overdrive8) e confere na leitura de volta se o driver aceitou.
- Enquanto o limite está ativo, um vigia a cada 3 s aumenta a velocidade da ventoinha se a placa passar do limite e alivia quando ela esfria. Em calor extremo, devolve ao driver.
- VOLTAR AO AUTOMÁTICO restaura a curva de fábrica. Ao fechar o programa a ventoinha também volta sozinha ao controle do driver; o limite escolhido fica salvo para a próxima abertura.
- Requer placa AMD com driver recente (RDNA em diante). Em NVIDIA (ou sem suporte no driver) o seletor fica desativado, porque a curva não é exposta por uma API pública.