# MouseNonware

Remapeia botões do mouse e cria atalhos e macros para **qualquer mouse** no Windows, inclusive os que não têm software próprio (ex.: Finalmouse ULX). Inspirado no X-Mouse Button Control, escrito do zero em C#/.NET 10.

> **Fase 7 em andamento:** código no GitHub e **atualização automática** (o app se atualiza sozinho ao abrir, só com versões assinadas pelo autor). Veja [Atualização automática](#atualização-automática-fase-7).
>
> **Fase 6 (aprovada):** vários mouses. Tela inicial com um cartão por mouse (cada um com seus perfis), catálogo de modelos, "Adicionar mouse", troca automática para o mouse que você mexeu por último (Raw Input) e desenho do mouse por família (formato 4 do arquivo, com conversão automática).
>
> **Estado:** Fases 1 a 5 aprovadas (a Fase 5 trouxe a nova interface estilo G Hub). O modo de repetição é da macro (formato 3 do arquivo, com conversão automática); a janela nova tem mouse desenhado com legendas, biblioteca com abas (arrastar ou teclado), editor de macro no centro, 3 temas (Estúdio, Grafite, Aurora), aplica na hora com Desfazer/Refazer (Ctrl+Z / Ctrl+Y) e o modo **Sequência** (ao apertar / enquanto segura / ao soltar).
>
> Fase 4 (interface e sistema): Tudo pode ser configurado pela janela (tema escuro, diagrama do mouse clicável, editor de macros com arrastar), o app continua funcionando **em segundo plano** depois de fechar a janela, pode **iniciar com o Windows** e fica leve (medido: ~0 % de CPU e ~20 MB de RAM).

## O que ele faz

- Captura os botões esquerdo, direito, meio, laterais X1/X2 e a roda (vertical e inclinação).
- Troca a função de um botão por:
  - uma combinação de teclas (`Ctrl+C`) ou uma sequência delas (`Ctrl+A`, depois `Ctrl+C`);
  - teclas de mídia (`PlayPause`, `VolumeUp`...);
  - outro clique de mouse;
  - abrir um programa, arquivo ou URL;
  - nada (botão desativado);
  - uma macro.
- Tecla ou clique num botão funciona **como a tecla de verdade**: fica apertado enquanto você segura o botão (Shift no botão lateral funciona como Shift; um clique remapeado deixa arrastar).
- Cada **macro** escolhe como se comporta: **uma vez**, **repetir enquanto segura**, **ligar e desligar** (um clique liga a repetição, outro desliga) ou **Sequência** (uma parte ao apertar, outra repetindo enquanto segura e outra ao soltar). No botão sobra o **curto/longo** (um clique rápido faz uma coisa, segurar faz outra).
- Combinações com o mouse: "X1 segurado + roda para cima = Volume +".
- **Editor de macros** com passos (tecla ↓/↑, clique, botão ↓/↑, roda, espera fixa, espera aleatória) e **gravador** de teclado e mouse com os tempos reais.
- Botões não configurados continuam funcionando normalmente.
- Atalho de emergência (**Ctrl+Alt+Pause**) que pausa tudo na hora, inclusive macros rodando, e solta as teclas que elas seguravam.
- **Perfis por aplicativo**: o perfil muda sozinho conforme o programa em foco (ex.: um para o `chrome.exe`, outro para o Premiere).
- **Lista de exclusão**: nos programas da lista (ex.: `VALORANT-Win64-Shipping.exe`) o app se **desliga por completo**: o hook do mouse é removido e as macros param.
- **Camadas** dentro de cada perfil: segure um botão (ou um atalho de teclado) para trocar todos os botões de função, ou alterne com um clique. Um aviso discreto na tela mostra a camada ativa.
- **Importar e exportar** um perfil (com as macros que ele usa) ou a configuração inteira.
- **Interface completa** com 3 temas escuros à escolha: mouse desenhado com uma legenda por botão, biblioteca de macros, teclas e ações para arrastar até os botões, editor de macros com arrastar e soltar. As mudanças valem na hora e dá para desfazer.
- Funciona **em segundo plano**, sem a janela aberta. Um **ícone perto do relógio** abre a janela e tem um menu (pausar/retomar, trocar de perfil, sair); ele muda quando o app está pausado ou desligado.
- **Iniciar com o Windows**, do jeito normal ou como administrador (Tarefa Agendada).

## O que ele NÃO consegue fazer

- **Botões tratados só no firmware** (ex.: o botão de DPI) não geram eventos no Windows, então o app não os vê.
- **Vários mouses**: o hook do Windows não diz de qual mouse veio o clique. Distinguir dois mouses exigiria a API Raw Input (ideia futura).
- **Janelas de administrador**: se o programa em foco roda como administrador e o MouseNonware não, o Windows não entrega a ele os cliques nem aceita as teclas simuladas (veja "UIPI" abaixo).
- **Movimento do mouse** não é gravado nas macros (só cliques, roda e teclas).
- **Apps da Microsoft Store (UWP)**: muitos rodam dentro do `ApplicationFrameHost.exe`, então o perfil por aplicativo enxerga esse nome, não o do app.
- **Atalhos de camada** são globais: enquanto o perfil está ativo, a combinação é "tomada" do Windows (outros programas não a recebem).

## Baixar

Baixe o `MouseNonware.exe` na [última versão (Releases)](https://github.com/LuizMhz/MouseNonware/releases/latest) e coloque numa pasta sua (ex.: `C:\Users\<você>\Apps\MouseNonware`). Precisa do [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download) (x64).

Na primeira vez o Windows (SmartScreen) pode avisar "aplicativo não reconhecido", porque o `.exe` não tem um certificado pago da Microsoft: clique em **Mais informações → Executar assim mesmo**. As atualizações seguintes são baixadas pelo próprio app e não mostram esse aviso.

Evite `C:\Program Files`: o app precisa poder trocar o próprio `.exe` para se atualizar (sem pedir administrador).

## Compilar, testar e rodar

Pré-requisito: [.NET SDK 10](https://dotnet.microsoft.com/download) no Windows 10 ou 11 (x64).

```powershell
dotnet build
dotnet test
dotnet run --project src\MouseNonware.App
```

Para ver o relatório de precisão do timer:

```powershell
dotnet test tests\MouseNonware.Input.Tests --logger "console;verbosity=detailed"
```

Gerar o executável (**recomendado**: arquivo único de ~2 MB, precisa do [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download) instalado):

```powershell
dotnet publish src\MouseNonware.App -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o artifacts\publish
```

Para um executável que roda **sem o .NET instalado**, use:

```powershell
dotnet publish src\MouseNonware.App -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o artifacts\publish-completo
```

Ele tem ~66 MB (133 MB sem a compressão) e usa mais memória (~80 MB privados em vez de ~16 MB), porque o .NET inteiro vai dentro do `.exe` e é descompactado na RAM ao abrir.

### Argumentos
- `--tray`: abre em segundo plano, sem mostrar a janela (é o que o "Iniciar com o Windows" usa).
- `--wait-pid N --updated`: usados só pelo próprio app ao reiniciar depois de se atualizar (Fase 7).

Variáveis de ambiente (para testes):
- `MOUSENONWARE_HOME`: outra pasta de configuração (nunca mexe na sua). Uma cópia com outra pasta não esbarra na "instância única" do app normal.
- `MOUSENONWARE_NO_UPDATE=1`: não procura atualizações.
- `MOUSENONWARE_UPDATE_URL`: procura atualização num servidor **local** (`http://localhost`/`127.0.0.1`) em vez do GitHub. A assinatura continua obrigatória.
- Abrir o app de novo enquanto ele roda não cria outra cópia: a janela da cópia que já está aberta aparece.

## Configuração

Fica em `%AppData%\MouseNonware\config.json`; os logs ficam em `%AppData%\MouseNonware\logs`. As preferências da própria janela (por enquanto, o que o X faz) ficam à parte, em `preferences.json`: valem na hora e não vão junto ao exportar a configuração.

### Mouses (formato 4, Fase 6)
Na primeira execução o arquivo nasce **sem mouses**: nada é remapeado até você adicionar o seu na tela inicial. Cada mouse é um cartão com os **próprios perfis**; macros, lista de exclusão e opções valem para todos.

```jsonc
{
  "formatVersion": 4,
  "showMouseToast": true,                   // aviso na tela quando o app troca de mouse sozinho
  "mice": [
    { "id": "3fa2c91b", "name": "Finalmouse ULX", "model": "finalmouse-ulx",
      "devices": [ { "key": "container:{…}", "vendorId": "361D", "productId": "0100", "name": "Finalmouse ULX" } ],
      "profiles": [ /* como abaixo */ ] }
  ]
}
```

- `model` é um modelo do catálogo embutido (ou `"generic"`). Ele só define o **desenho**; os botões funcionam igual em qualquer um.
- `devices`: os aparelhos ligados ao cartão (a chave é o "container ID" do Windows, um por aparelho físico). O app usa o cartão do **mouse que se mexeu por último**.
- Um cartão **sem aparelho** vale para qualquer mouse que não esteja em outro cartão (só o primeiro deles). Mouse fora dos cartões **não é remapeado**.
- Na conversão de um arquivo antigo, os perfis viram o cartão **Mouse genérico**, sem aparelho: tudo continua funcionando como antes.

Os perfis de cada mouse seguem o formato abaixo (exemplo da Fase 5, ainda sem `mice`):

```jsonc
{
  "formatVersion": 3,
  "ignoreAllInjectedInput": false,          // true = ignora TODA entrada simulada (ex.: acesso remoto)
  "emergencyHotkey": "Ctrl+Alt+Pause",
  "showLayerToast": true,                   // aviso na tela ao trocar de camada
  "excludedApps": [ "VALORANT-Win64-Shipping.exe" ],
  "profiles": [
    { "name": "Padrão", "apps": [], "layers": [
        { "name": "Base", "bindings": [
            { "button": "XButton1", "action": { "type": "keys", "keys": "Ctrl+C" } },
            { "button": "XButton2", "action": { "type": "keys", "keys": "Ctrl+V" } },
            { "button": "WheelUp",   "whileHeld": "XButton1", "action": { "type": "media", "command": "VolumeUp" } },
            { "button": "WheelDown", "whileHeld": "XButton1", "action": { "type": "media", "command": "VolumeDown" } }
        ] }
    ] }
  ],
  "macros": []
}
```

### Versões do formato, migração e backups
- `formatVersion` diz em que formato o arquivo está. Um arquivo antigo é **convertido sozinho** ao abrir, e o original fica guardado em `backups\pre-migracao-v<versão>-<data>.json`:
  - **versão 1** (Fases 1 e 2): as regras viram a camada "Base" do perfil "Padrão";
  - **versão 2** (Fases 3 e 4): o modo de repetição sai da regra do botão e vai para a macro. Uma macro usada com modos diferentes ganha uma cópia ("Nome (repetir)"); uma tecla, sequência, clique ou mídia que repetia vira uma macro ("Repetir Ctrl+C"); "abrir programa" que repetia passa a abrir uma vez. A janela mostra o que mudou.
  - **versão 3** (Fase 5): os perfis vão para o cartão "Mouse genérico" da lista `mice`.
- Perfis exportados por versões antigas passam pela mesma conversão ao importar.
- **Backups:** a janela aplica cada mudança na hora, então ela não copia o arquivo a cada clique. A versão anterior é copiada para `%AppData%\MouseNonware\backups\config-<data>.json` na **primeira mudança de cada vez que o app abre** e depois **no máximo a cada 10 minutos**. Importar uma configuração sempre faz backup. Ficam os 10 mais recentes.
- Um arquivo de uma versão **mais nova** que o app é recusado (com mensagem), em vez de ser lido pela metade.

### Perfis
- O **primeiro** perfil da lista é o **padrão**: vale quando nenhum outro combina com o programa em foco.
- Os outros têm `"apps"`: `"chrome.exe"` (vale em qualquer pasta), `"chrome"` (o `.exe` é acrescentado) ou um caminho completo `"C:\\Apps\\editor.exe"` (só esse arquivo; aceita `%VARIAVEIS%`). Maiúsculas não importam.
- **Prioridade:** exclusão > perfil do app > padrão. Se o mesmo programa estiver em dois perfis, vale o que vem primeiro.

```jsonc
{ "name": "Chrome", "apps": ["chrome.exe", "msedge.exe"], "layers": [
    { "name": "Base", "bindings": [
        { "button": "XButton1", "action": { "type": "keys", "keys": "Ctrl+Shift+T" } }
    ] }
] }
```

### Lista de exclusão
`"excludedApps"` usa as mesmas regras de nome/caminho. Quando um desses programas ganha o foco, o app **remove o hook do mouse**, cancela macros e solta os atalhos de camada; ao sair do programa, tudo volta. O jogo do VALORANT vem na lista por padrão. Mesmo processos protegidos (que não deixam ler o caminho) são reconhecidos pelo nome.

### Camadas
Cada perfil tem uma ou mais camadas; a primeira é a **base**. As outras são ligadas por um botão ou por um atalho de teclado:

```jsonc
"layers": [
  { "name": "Base", "bindings": [
      { "button": "XButton2", "action": { "type": "layer", "layer": "Edição", "mode": "hold" } },
      { "button": "WheelRight", "action": { "type": "layer", "layer": "Edição", "mode": "toggle" } }
  ] },
  { "name": "Edição", "hotkey": "Ctrl+Alt+1", "hotkeyMode": "toggle", "bindings": [
      { "button": "XButton1", "action": { "type": "keys", "keys": "Ctrl+Z" } }
  ] }
]
```

- **`mode`:** `hold` (padrão nos botões) = a camada vale enquanto o botão estiver segurado; `toggle` = um clique liga, outro desliga. A roda só aceita `toggle`.
- **`hotkey`:** atalho de teclado global (precisa de Ctrl/Alt/Shift/Win + uma tecla). `hotkeyMode` padrão: `toggle`.
- **Herança (`inheritBase`, padrão `true`):** um botão sem regra na camada usa a regra da base, então a camada só lista o que **muda**. Com `false`, os botões sem regra funcionam normalmente; mesmo assim, os botões que trocam de camada na base continuam valendo (nunca fica preso numa camada).
- Com dois "segurar" ao mesmo tempo, vale o mais recente. Ao soltar todos, volta para a camada escolhida pelo "alternar" (ou a base). Trocar de programa volta para a base.
- Limite: 8 camadas por perfil. Um botão usado em combinação ("X1 + roda") não pode trocar de camada.

### Importar e exportar
- **Exportar…** (em **Gerenciar perfis…**) grava o perfil escolhido e as macros que ele usa num arquivo `.mnprofile.json`.
- **Importar…** acrescenta o perfil no fim da lista. Nome repetido ganha " (2)"; macro com o mesmo nome e passos diferentes entra como "Nome (importada)", e as regras do perfil passam a usá-la. Vale na hora, e **Ctrl+Z** desfaz a importação.
- Em **Opções**, **Exportar/Importar configuração…** copia ou troca a configuração inteira (também só vale ao salvar; a anterior vai para os backups).

### Botões
`Left`, `Right`, `Middle`, `XButton1`, `XButton2`, `WheelUp`, `WheelDown`, `WheelLeft`, `WheelRight`.

### Ações

| Tipo | Exemplo |
|---|---|
| Combinação de teclas | `{ "type": "keys", "keys": "Ctrl+Shift+T" }` |
| Sequência | `{ "type": "keySequence", "sequence": ["Ctrl+A", "Ctrl+C"], "delayMs": 20 }` |
| Clique | `{ "type": "mouseClick", "button": "Middle" }` |
| Abrir | `{ "type": "launch", "target": "%WINDIR%\\notepad.exe", "arguments": "" }`; também URL ou arquivo |
| Mídia | `{ "type": "media", "command": "PlayPause" }`; também `NextTrack`, `PreviousTrack`, `Stop`, `VolumeUp`, `VolumeDown`, `Mute` |
| Desativar | `{ "type": "disable" }` |
| Macro | `{ "type": "macro", "macro": "Nome da macro" }` |

**Teclas:** nomes como `A`, `F5`, `Enter`, `Esc`, `Ctrl`, `Alt`, `Shift`, `Win`, `PgUp`, `Delete`, `VolumeUp`, `Mute`, `PlayPause`, `BrowserBack`...

### Modo do botão

| `mode` do botão | O que faz | Opções |
|---|---|---|
| `once` (padrão) | **Tecla ou clique de botão do mouse:** fica apertado enquanto o botão estiver segurado, e é solto junto com ele. **Macro:** segue o modo da própria macro (veja Macros). **Outras ações** (mídia, sequência, abrir...): disparam ao apertar; se ainda estão rodando, um novo aperto é ignorado. | |
| `shortLong` | Clique rápido → `action`; segurar além do limite → `longAction`. Aqui as macros rodam uma vez. | `longPressMs` (padrão 400), `longAction` |

Desde o formato 3, `repeatWhileHeld` e `toggle` não valem mais no botão: são modos da macro.

**Tecla segurada × teclado de verdade:** o Windows não faz a repetição automática de teclas simuladas. Segurar um botão com "V" escreve um "v" só (mas Shift, Ctrl ou W em jogos ficam apertados, que é o que importa ali). Para repetir, use uma macro que repete.

```jsonc
{ "button": "XButton2", "mode": "shortLong", "longPressMs": 500,
  "action": { "type": "media", "command": "PlayPause" },
  "longAction": { "type": "macro", "macro": "Assinatura" } }
```

- A roda só aceita `once`, porque ela não tem "soltar"; uma macro que repete roda uma vez na roda.
- **Botão segurado como modificador:** se X1 participa de uma combinação, a ação própria dele dispara ao **soltar**, e só se a roda não foi usada. Se ele não tiver ação própria, o clique original é reenviado ao soltar. Por isso um botão modificador sempre usa o modo `once` (outro modo é trocado e avisado na janela).
- **Botão esquerdo:** remapeá-lo exige confirmação. Na janela, ao escolher uma ação para ele (uma vez por edição); ao abrir o app, se o arquivo já tiver uma regra para ele (uma vez por execução).

### Macros

```jsonc
"macros": [
  { "name": "Assinatura", "steps": [
      { "type": "keyDown", "key": "LShift" },
      { "type": "keyDown", "key": "A" }, { "type": "keyUp", "key": "A" },
      { "type": "keyUp", "key": "LShift" },
      { "type": "delay", "ms": 30 },
      { "type": "randomDelay", "minMs": 20, "maxMs": 60 },
      { "type": "click", "button": "Left" },
      { "type": "mouseDown", "button": "Right" }, { "type": "mouseUp", "button": "Right" },
      { "type": "wheel", "button": "WheelDown" }
  ] }
]
```

| `mode` da macro | O que faz no botão | Opções |
|---|---|---|
| `once` (padrão) | Roda uma vez a cada aperto. | |
| `repeatWhileHeld` | Roda ao apertar e repete enquanto o botão estiver segurado. | `repeatIntervalMs` (padrão 100, mínimo 5) |
| `toggle` | 1º aperto liga a repetição, 2º aperto desliga. | `repeatIntervalMs` |
| `sequence` | Três listas de passos: `onPress` roda ao apertar; `whileHolding` repete enquanto o botão está segurado (cada volta termina antes de parar); `onRelease` roda ao soltar. `steps` fica vazio. | `repeatIntervalMs` (entre o início de uma volta e o da próxima) |

```jsonc
{ "name": "Clique automático", "mode": "toggle", "repeatIntervalMs": 50,
  "steps": [ { "type": "click", "button": "Left" } ] }
```

```jsonc
{ "name": "Shift + cliques", "mode": "sequence", "repeatIntervalMs": 80,
  "onPress":      [ { "type": "keyDown", "key": "LShift" } ],
  "whileHolding": [ { "type": "click", "button": "Left" } ],
  "onRelease":    [ { "type": "keyUp", "key": "LShift" } ],
  "steps": [] }
```

O modo só vale quando a macro está sozinha num botão. Na roda, numa combinação ou no clique curto/longo ela roda uma vez (na Sequência: "ao apertar" e depois "ao soltar", sem a parte do meio).

- **Sequência:** as três partes dividem as teclas seguradas (um Shift apertado em "ao apertar" pode ser solto em "ao soltar"). Se a macro for interrompida (emergência, Pausar, troca de configuração), a parte "ao soltar" **não** roda, mas o que estava apertado é solto.

- Os passos sem espera entre eles são enviados ao Windows num lote só (chegam juntos, sem outro evento no meio).
- **Teclas e botões presos:** se a macro for interrompida (soltar no modo repetir, atalho de emergência, Pausar) ou terminar sem soltar algo, o app solta tudo o que ela apertou, na ordem inversa.
- Uma macro com um passo inválido é ignorada inteira, e o erro aparece na janela.

## Interface

A janela tem quatro partes:
- o **trilho** à esquerda: Seus mouses (tela inicial), Botões, Lista de exclusão, Diagnóstico e, embaixo, Opções;
- a **barra do topo**: o mouse aberto (clique para voltar aos cartões), o perfil em edição (menu com os perfis, "Novo perfil" e "Gerenciar perfis…"), Desfazer/Refazer, Pausar e o estado do app ("Ativo", "Pausado", "Desligado", "Gravando");
- a **biblioteca** (abas Macros, Teclas e Ações), na tela de botões e no editor de macro;
- o **centro**, com a tela escolhida.

**Tudo vale na hora:** cada mudança é aplicada cerca de meio segundo depois de você parar de mexer (o rodapé mostra "Aplicado às 10:42"). **Ctrl+Z** desfaz e **Ctrl+Y** (ou Ctrl+Shift+Z) refaz, até 50 passos, voltando também a tela em que você estava. Se algo estiver errado (ex.: uma macro sem nome), o rodapé mostra os problemas e o app continua com a configuração anterior até você corrigir (a mesma validação de quando o app lê o arquivo).

### Seus mouses (tela inicial)
- Um **cartão** por mouse: desenho, nome, modelo, aparelho ligado e o selo **Em uso**. Clique para abrir os botões dele.
- Ações do cartão: renomear, **ligar ao mouse em uso** (o último que se mexeu), trocar o modelo (os perfis continuam), desligar o aparelho e remover.
- **+ Adicionar mouse**: à esquerda, os aparelhos ligados agora (o último que se mexeu já vem marcado); à direita, a busca no catálogo. O nome que o aparelho informa preenche a busca quando dá (ex.: "Razer Viper V3 Pro"); a Zowie, por exemplo, não informa o modelo.
- Ao trocar de mouse sozinho, um aviso pequeno mostra o nome do cartão (Opções → desligar).

### Botões
- O mouse aparece desenhado (imagem da **família** do modelo: simétrico, ergonômico, canhoto espelhado, ambidestro, compacto), com uma **legenda** por botão: o nome e o que ele faz. Legenda apagada = comportamento normal; em itálico = vem da camada Base; selo **M** = macro.
- **Clique** num botão (no desenho ou na legenda) para abrir os detalhes dele no centro, com **← Voltar**.
- **Arraste** um item da biblioteca até uma legenda (ou até o desenho): a legenda acende e mostra "Soltar para atribuir". **Pelo teclado:** escolha o item, **Enter**, depois **Tab/setas** até o botão e **Enter** (Esc cancela).
- **Detectar botão**: clique e aperte um botão do mouse de verdade; os detalhes dele abrem.
- **Mostrar outros botões**: a roda para os lados (inclinação), que o ULX não tem.
- **Camadas** embaixo do mouse: Base | outras | **+**. A engrenagem abre nome, atalho de teclado opcional, "segurar ou alternar" e "herdar as regras da base".

### Detalhes de um botão
- O que ele faz (atalho, sequência, clique, abrir, mídia, macro, camada, desativar) e **Restaurar padrão**.
- **Avançado**: clique curto/longo e **combinações** ("este botão enquanto outro está segurado").

### Biblioteca
- **Macros**: as suas macros (o ícone mostra o modo; o lápis abre o editor) e **Criar macro**.
- **Teclas**: atalhos prontos (Copiar, Colar, Desfazer, Alt+Tab, Win+D, fechar/reabrir aba…) e "Atalho personalizado…".
- **Ações**: mídia, cliques, camadas, abrir programa, sequência de atalhos, desativar, comportamento normal.
- A busca filtra a aba aberta.

### Editor de macro
- Nome, onde a macro é usada e **Excluir macro** (avisa quantas regras dependem dela).
- **Modo** em cartões: Uma vez, Repetir enquanto segura, Ligar e desligar, Sequência (com o intervalo quando repete).
- **Blocos** (apertar/soltar tecla, clique, apertar/soltar botão, roda, espera, espera aleatória): arraste para a lista ou clique para inserir depois do passo escolhido. Arraste os passos (pela alça ⋮⋮) para mudar a ordem.
- No modo **Sequência** aparecem três listas: Ao apertar, Enquanto segura, Ao soltar. A lista em que você clicou por último recebe os blocos e a gravação.
- **Gravar** registra teclado e mouse com os tempos reais (dá para desligar o mouse ou os tempos). O hook de teclado só existe enquanto grava; durante a gravação os remapeamentos ficam pausados. O clique em "Gravar" e o clique em "Parar" são descartados.
- Renomear uma macro (ou uma camada) atualiza todas as regras que a usam.

### Perfis
- **Gerenciar perfis…** (no menu do perfil): lista (arraste para mudar a ordem; o primeiro é o **padrão**), **Novo**, **Importar…**, e no perfil escolhido: nome, programas em que ele vale (digite, escolha na lista de programas abertos ou **Procurar .exe…**), **Duplicar**, **Exportar…**, **Excluir**.

### Lista de exclusão e Opções
- **Lista de exclusão**: os programas em que o app se desliga (veja acima).
- **Opções**: **Aparência** (tema Estúdio, Grafite ou Aurora, vale na hora), iniciar com o Windows, o que o X faz, atalho de emergência, aviso de camada, ignorar entrada simulada, exportar/importar configuração e atalhos para as pastas de configuração, backups e logs.

> Salvar pela janela reescreve o `config.json` e **remove comentários** que você tenha escrito à mão (a pasta `backups` guarda a versão anterior). As macros ficam só nesse arquivo local; o log nunca registra teclas.

Depois de editar o arquivo à mão, clique em **Recarregar config** no **Diagnóstico**. A janela mostra o arquivo novo, e **Ctrl+Z** volta ao que estava antes.

### Fechar e sair
- Na **primeira vez** que você fecha a janela (X ou Alt+F4), o app pergunta: **deixar rodando em segundo plano** ou **encerrar**. A resposta fica guardada e não é perguntada de novo. Para mudar, vá em **Opções → Ao fechar a janela** (inclusive para voltar a perguntar).
- **Sair** no menu do ícone perto do relógio sempre encerra.
- Mudanças que ainda não valeram (por causa de um problema no rodapé) são avisadas antes de fechar: fechar assim as descarta. Ao sair do Windows (logoff ou desligar), o app fecha sem perguntas.
- **Diagnóstico** (botão no topo ou no menu do ícone) é a janela das fases anteriores: eventos ao vivo, eventos por segundo, regras carregadas.

## Segundo plano e o ícone perto do relógio

Com a janela fechada, o app continua funcionando **em segundo plano**: os botões seguem remapeados e as macros funcionam. Para mexer nele, use o **ícone do MouseNonware perto do relógio** (se não aparecer, clique na setinha **^** ao lado dos ícones; dá para arrastá-lo para fora dela).

| Ação | Como |
|---|---|
| Abrir a janela | clique no ícone (ou botão direito → **Abrir MouseNonware**) |
| Pausar / retomar | botão direito → **Pausar remapeamentos** (mostra também o atalho de emergência) |
| Trocar de perfil | botão direito → **Perfil** → escolha um. **Automático** volta à troca pelo programa em foco. O perfil fixado vale até você voltar ao automático ou fechar o app; a lista de exclusão continua valendo. |
| Diagnóstico | botão direito → **Diagnóstico** |
| Encerrar | botão direito → **Sair** |

O ícone mostra o estado: **azul** = ativo, **cinza com pausa laranja** = pausado, **cinza com risco vermelho** = desligado (programa da lista de exclusão em foco). Passe o mouse para ver o perfil e a camada em uso.

## Iniciar com o Windows

Em **Opções → Iniciar com o Windows** (vale na hora, não precisa salvar):

| | Iniciar normalmente (recomendado) | Iniciar como administrador |
|---|---|---|
| Como | Valor `MouseNonware` em `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`, com `"…\MouseNonware.exe" --tray` | Tarefa `MouseNonware` no **Agendador de Tarefas**, disparada no seu logon, com "executar com privilégios mais altos" |
| Precisa de administrador? | Não | Uma vez, para criar ou apagar a tarefa (aparece o aviso do UAC) |
| O app roda como | usuário comum | administrador, **sem** o aviso do UAC a cada logon |
| Funciona em janelas de administrador? | Não (veja UIPI) | Sim |
| Aparece em | Gerenciador de Tarefas → Inicializar (dá para desativar lá; a tela de Opções mostra isso) | Agendador de Tarefas |

**Por que a Tarefa Agendada?** Um programa na chave Run que pede administrador mostraria o aviso do UAC toda vez que você entra no Windows (e o Windows às vezes nem o abre). O Agendador de Tarefas pode iniciar um programa já com privilégios altos, sem perguntar, porque você autorizou **uma vez** ao criar a tarefa. A tarefa é criada com duas correções em relação ao padrão do Agendador: sem limite de tempo (o padrão encerra o programa depois de 3 dias) e com prioridade normal (o padrão é "abaixo do normal"), e roda também na bateria.

Se você mover o `.exe` de pasta, ou desativar o app no Gerenciador de Tarefas e quiser reativar, clique em **Registrar de novo**.

## Atualização automática (Fase 7)

Ao abrir, o app pergunta ao GitHub qual é a última versão publicada (`api.github.com/repos/LuizMhz/MouseNonware/releases/latest`, uma consulta por abertura, sem enviar nenhum dado seu). Se houver uma mais nova:

1. baixa o `MouseNonware.exe` e o `MouseNonware.exe.sig` **em segundo plano** (o app já está funcionando enquanto isso);
2. **confere a assinatura**: cada versão é assinada (ECDSA P-256) com uma chave privada que fica só no PC do autor; o app traz a chave pública e recusa qualquer arquivo cuja assinatura não confira. A mensagem assinada inclui a versão, então um `.exe` antigo não pode ser republicado como novo. Assim, mesmo quem invadisse a conta do GitHub não conseguiria mandar um vírus pelo atualizador;
3. renomeia o `.exe` em uso para `MouseNonware.exe.old` (o Windows deixa renomear, não sobrescrever), põe o novo no lugar e **reinicia** (em segundo plano, se estava assim). Durante a gravação de uma macro, espera ela terminar;
4. avisa "MouseNonware atualizado para X" com a primeira linha das novidades; a nota inteira fica em **Opções → Atualizações**. O `.old` é apagado na abertura seguinte.

Se algo falhar (sem internet, GitHub fora, arquivo recusado, pasta protegida), o app continua na versão atual e tenta de novo na próxima abertura. Em **Opções → Atualizações** dá para desligar ("Atualizar sozinho ao abrir") e procurar na hora. Rodando pelo código (pasta `bin`), o app não procura atualizações.

Só atualiza para frente. Versões: `0.<fase>.<correção>` (ex.: 0.7.0, 0.7.1).

### Publicar uma versão (quem mantém o projeto)

1. Aumente a `<Version>` em `Directory.Build.props` e faça o commit.
2. Rode `.\tools\publicar.ps1 -Notas "O que mudou."` (com `-Ensaio` faz tudo menos enviar).

O script roda os testes, gera o `.exe` (Release, arquivo único), assina com a chave privada (`%USERPROFILE%\.mousenonware-assinatura\assinatura-privada.pem`, **nunca** no repositório), confere a assinatura com a chave pública que está no app (`UpdateKeys.cs`), envia o código, cria a etiqueta `vX.Y.Z` e a Release com os dois arquivos. A ferramenta de assinatura é `tools/MouseNonware.Release` (`keygen`, `sign`, `verify`).

**Guarde uma cópia da chave privada** (ex.: num pendrive). Se ela se perder, uma versão nova com outra chave não é aceita pelo app de quem já tem: cada um teria de baixar a versão nova à mão uma vez.

## Consumo de CPU e memória

Medido no executável de arquivo único (Release), Windows 10, 30 s parado em cada estado:

| Estado | CPU | Memória (working set) | Memória privada |
|---|---|---|---|
| Só em segundo plano (sem janela) | 0,003 % | **19 MB** | 16 MB |
| Janela aberta | 0,01 % | 98 MB | 54 MB |
| Depois de fechar a janela | 0,000 % | **26 MB** | 46 MB |

O que foi feito para chegar lá:
- **Timers só quando precisam**: o aviso de camada só verifica a camada se o perfil tem mais de uma e o aviso está ligado; a janela só atualiza o status enquanto está aberta. Parado, o app só acorda quando o Windows entrega um clique.
- **A janela é destruída ao fechar** (não só escondida), e depois disso o app pede uma coleta de lixo e devolve ao Windows as páginas de memória que só a janela usava (`SetProcessWorkingSetSize`).
- **Desenho por software** (CPU) em vez de DirectX: a janela aberta ocupa ~30 MB a menos, e a interface é simples demais para a diferença de velocidade aparecer.
- O ícone perto do relógio é criado sem o "modo de eficiência" do Windows 11, que baixaria a prioridade do processo (e atrasaria o hook).

**Fase 6 (vários mouses):** só em segundo plano, com um cartão ligado a um aparelho (detecção do mouse em uso ligada), 0,010 % de CPU e 19 MB de working set. Com o mouse em movimento, o Raw Input gasta ~16 µs de CPU por relatório: ~0,03 % da máquina a ~270 relatórios/s (Zowie ZA12). Num mouse de 8000 Hz em movimento contínuo isso pode chegar a ~13 % de um núcleo enquanto ele se mexe (0 parado). O Raw Input só fica ligado com a janela aberta ou quando algum cartão tem aparelho.

"Working set" é quanto da memória do app está na RAM agora (é o número do Gerenciador de Tarefas); "privada" é o que foi reservado só para ele, esteja na RAM ou não.

## Precisão das esperas

As esperas de macro usam um timer de alta resolução do Windows (`CreateWaitableTimerEx` com `CREATE_WAITABLE_TIMER_HIGH_RESOLUTION`, Windows 10 1803+). Ele acorda até 0,5 ms antes do prazo, e o último trecho é feito com espera ativa curta medida pelo `Stopwatch`. Medido nesta máquina (Windows 10 22H2, 40 amostras por linha; erro = atraso além do pedido):

| Pedido | HighResolutionDelay (erro médio / máx.) | `Task.Delay` (erro médio / máx.) |
|---|---|---|
| 1 ms | 0,05 / 0,58 ms | 14,4 / 15,2 ms |
| 5 ms | 0,06 / 0,53 ms | 10,7 / 11,1 ms |
| 10 ms | 0,13 / 0,53 ms | 5,7 / 6,2 ms |
| 50 ms | 0,10 / 0,55 ms | 12,4 / 13,7 ms |

Nunca acorda antes do prazo. Em sistemas sem o timer de alta resolução o app usa um timer comum com margem maior (fica preciso, mas gasta mais CPU) e avisa no log.

## Avisos importantes

### Jogos com anti-cheat
Jogos com anti-cheat que proíbe macros (Valorant/Vanguard, FACEIT e outros) podem **banir** a conta de quem usa remapeadores com macros. O MouseNonware é feito para produtividade e uso geral. **Coloque esses jogos na lista de exclusão** (`excludedApps`): com o jogo em foco o app remove o hook do mouse e não simula nada. Isso reduz o risco, mas não há garantia sobre o que cada anti-cheat considera proibido; o mais seguro continua sendo **fechar o app antes de jogar**.

### Programas como administrador (UIPI)
O Windows isola processos de níveis diferentes (User Interface Privilege Isolation). Se a janela em foco roda como administrador (ex.: Gerenciador de Tarefas, alguns jogos e instaladores) e o MouseNonware não, o hook não recebe os cliques nela e o SendInput é ignorado. Para funcionar nessas janelas, rode o MouseNonware como administrador.

### Antivírus
Um app com **hook global de mouse** e **simulação de teclado** usa as mesmas APIs que keyloggers e trapaças usam (`SetWindowsHookEx`, `SendInput`), então alguns antivírus desconfiam por heurística, sobretudo de executáveis novos e sem assinatura digital. Como verificar:
- compile você mesmo a partir deste código-fonte;
- envie o `.exe` ao [VirusTotal](https://www.virustotal.com) e veja quais mecanismos acusam e por quê;
- confira no código (`InputHookThread.StartRecording`) que o hook de **teclado** só é ligado durante a gravação de macros e que o log nunca grava teclas.

## Arquitetura

```
 ┌─────────────────────────── App (WPF, MVVM) ───────────────────────────┐
 │ Janela principal · Ícone e menu · Diagnóstico · Iniciar com o Windows │
 │ Editor (ViewModels sobre o documento) · AppHost (liga as camadas)     │
 └───────┬───────────────────────────┬──────────────────────────┬────────┘
         │                           │                          │
 ┌───────▼────────┐        ┌─────────▼─────────┐      ┌─────────▼──────────┐
 │    Storage     │        │      Engine       │      │       Input         │
 │ config.json    │──────► │ InputRouter       │ ◄────│ InputHookThread     │
 │ versão/migração│        │ TriggerDispatcher │      │ SendInputSender     │
 │ backups        │        │ ActionRunner      │─────►│ HighResolutionDelay │
 │ import/export  │        │ ProfileResolver   │      │ ForegroundWatcher   │
 └────────────────┘        │ LayerComposer     │      │ ShellProcessLauncher│
                           │ (sem Win32/WPF)   │      │ única camada Win32  │
                           └───────────────────┘      └─────────────────────┘
```

Fluxo de um clique:

```
 Thread do hook (prioridade alta)               Thread do executor          Tarefas (uma por ativação)
 ────────────────────────────────               ──────────────────          ──────────────────────────
 GetMessage ◄── Windows entrega o clique
   └► HookCallback (microssegundos)
        ├ movimento? → repassa e sai
        ├ InputRouter.OnMouseEvent → Pass/Block
        ├ evento (Pressed/Released/Fired) ─► fila (Channel) ─► TriggerDispatcher
        │                                                        └ aplica o modo ─► ActionRunner → SendInput
        │                                                                            (esperas no timer de alta resolução)
        └ diagnóstico → fila circular sem lock ─────────────► interface (a cada 50 ms)
```

Troca de perfil:

```
 Thread do vigia de foco                         Thread do hook
 ───────────────────────                         ──────────────
 SetWinEventHook(EVENT_SYSTEM_FOREGROUND)
   └► janela → PID → QueryFullProcessImageName
        └► ProfileResolver (exclusão > app > padrão)
             ├ perfil → InputRouter.UpdateProfile (troca de referência, sem lock)
             │          + atalhos de camada ───────────► RegisterHotKey
             └ excluído → cancela macros ──────────────► remove o hook (volta ao sair)
```

| Projeto | Responsabilidade |
|---|---|
| `src/MouseNonware.Engine` | Regras, máquina de estados, modos de disparo, execução de macros, limpeza da gravação. Sem Win32 nem WPF: 100% testável. |
| `src/MouseNonware.Input` | Hooks WH_MOUSE_LL e WH_KEYBOARD_LL (este só gravando), SendInput, RegisterHotKey, timer de alta resolução (Win32 via CsWin32). |
| `src/MouseNonware.Storage` | JSON com número de versão, migrações e backup; catálogo de mouses; assinatura das versões (`Updates/`). |
| `src/MouseNonware.App` | Interface WPF (janela principal, páginas, diagrama, editor de macros), ícone perto do relógio, iniciar com o Windows, instância única, log. |
| `tests/MouseNonware.Tests` | Testes xUnit da Engine e do Storage (inclui prioridade de perfil, camadas, migração e importação), com relógio e envio falsos. |
| `tests/MouseNonware.App.Tests` | Testes da interface sem abrir janelas: editor (abrir e salvar sem mudar nada, renomear segue as referências, alterações), páginas (diagrama, camadas, arrastar passos), Tarefa Agendada e captura de atalhos. |
| `tests/MouseNonware.Input.Tests` | Testes de integração com o Windows real (precisão do timer). |
| `tools/MouseNonware.Release` | Ferramenta de quem publica: cria as chaves, assina e confere o `.exe` (Fase 7). Não vai para o app. |
| `tools/publicar.ps1` | Publica uma versão no GitHub (testes → compilar → assinar → Release). |

## Pacotes NuGet

| Pacote | Projeto | Motivo | Licença |
|---|---|---|---|
| Microsoft.Windows.CsWin32 | Input | Gera as assinaturas Win32 a partir dos metadados oficiais da Microsoft (sem P/Invoke copiado à mão). Só em tempo de compilação. | MIT |
| Serilog | Input, App | Log estruturado. | Apache-2.0 |
| Serilog.Sinks.File | App | Grava o log em arquivo rotativo. | Apache-2.0 |
| CommunityToolkit.Mvvm | App | MVVM com geradores de código (`[ObservableProperty]`, `[RelayCommand]`). | MIT |
| H.NotifyIcon.Wpf | App | Ícone perto do relógio (área de notificação) com menu WPF (o WPF não tem um; a alternativa seria o `NotifyIcon` do Windows Forms, que traz o WinForms inteiro e um menu com outro visual). Fase 4. | MIT |
| xunit, xunit.runner.visualstudio, Microsoft.NET.Test.Sdk, coverlet.collector | Tests | Testes unitários e cobertura (modelo padrão do `dotnet new xunit`). | Apache-2.0 / MIT |

As Fases 2 e 3 não adicionaram nenhum pacote; a Fase 4 adicionou só o H.NotifyIcon.Wpf. As Fases 5, 6 e 7 não adicionaram pacotes (a assinatura da Fase 7 usa o ECDSA que já vem no .NET; o download, o `HttpClient` do .NET).

## Fontes

Cada tema usa uma fonte, embutida no app (pasta `src/MouseNonware.App/Fonts`). Só as espessuras que o app usa: Regular, SemiBold e Bold. Todas têm a licença **SIL Open Font License 1.1**, que permite embutir e redistribuir; o texto da licença vai junto (dentro do app e nesta pasta do repositório, `*-OFL.txt`). Se alguma faltar, o tema cai para Segoe UI.

| Tema | Fonte | Origem | Tamanho |
|---|---|---|---|
| Estúdio | Manrope | Google Fonts (`fonts.gstatic.com`, versão v23) | 3 × ~96 KB |
| Grafite | Inter | Google Fonts (`fonts.gstatic.com`, versão v21) | 3 × ~325 KB |
| Aurora | Plus Jakarta Sans | repositório oficial `tokotype/PlusJakartaSans` (GitHub) | 3 × ~129 KB |

Total: ~1,7 MB. Baixadas em 15/12/2026 (Fase 6).

## Licença

Código: [MIT](LICENSE). Fontes: SIL Open Font License 1.1 (ver acima). Imagens do mouse (`src/MouseNonware.App/Resources/Mice`): do autor do projeto.
