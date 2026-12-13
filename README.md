# ChainZViewHub

**ChainZViewHub** e uma aplicacao desktop para Windows (C# WPF + Microsoft Edge WebView2) inspirada na estetica de **TRON: Legacy**, criada para gerir entre **2 e 10 contas de streaming em simultaneo** com sessoes isoladas, baixo consumo de recursos e ferramentas dedicadas para a Twitch.

[![Transferir Ultima Versao](https://img.shields.io/badge/Transferir-ChainZViewHub%20v3.0.0-00E5FF?style=for-the-badge&logo=windows)](https://github.com/ChainsPT/ChainZViewHub/releases/latest)

## Funcionalidades principais

- **2 a 10 contas isoladas em simultaneo:** Alterna o numero de contas ligadas em tempo real sem perder cookies nem iniciar sessao novamente.
- **Modo Foco sem pausas:** Amplia qualquer conta mantendo as restantes ativas na faixa lateral.
- **Favoritos + Visao de Moderador:** Guarda canais favoritos, marca canais com moderacao (MOD) e escolhe entre NORMAL, MOD C1 ou MOD TODAS.
- **Piloto Automatico:** ECO 160P, WATCHDOG anti-erro (#1000-#5000 e freeze), AUTO-BAU, LIMPAR UI nas Contas 2-10 e atalho DROPS.
- **Radar LIVE e Auto-Swap:** Destaca favoritos em direto via API Twitch Helix com troca automatica se o canal ficar offline.
- **Presets, System Tray e Extensoes:** Workspaces num clique, minimizacao para a bandeja do sistema e suporte a extensoes (7TV, BetterTTV, FrankerFaceZ).

## Requisitos e Instalacao

- **Requisitos:** Windows 10 ou Windows 11 (64 bits). O runtime .NET 10 esta incluido no instalador e o WebView2 e instalado automaticamente se faltar.
1. Acede a [**Ultima Release**](https://github.com/ChainsPT/ChainZViewHub/releases/latest) e transfere **ChainZViewHub-Setup-v3.0.0.exe**.
2. Executa o instalador. Se aparecer o aviso do Windows SmartScreen, clica em **Mais informacoes** -> **Executar mesmo assim**.
3. Abre o **ChainZViewHub** pelo atalho no Ambiente de Trabalho ou no Menu Iniciar.

## Guia rapido de utilizacao

1. Escolhe entre **2 e 10** contas na barra superior e usa **FOCO** para fazer login em cada uma.
2. Escreve o nome de um canal Twitch ou cola o URL e pressiona **Enter** (ou **ENVIAR A TODAS**).
3. Usa **+ FAV** (com **TENHO MOD: ON** nos canais onde moderas) para guardar favoritos e **RADAR: CONFIG** para ativar o estado LIVE via Twitch Developer Console.
4. Para extensoes (7TV/BetterTTV), clica em **EXT**, copia a pasta descompactada (sem *_metadata*) para a pasta **Extensions** e clica em **SINCRONIZAR AGORA**.

## Privacidade e dados locais

Todos os perfis, cookies, favoritos, presets e credenciais da API ficam guardados apenas no teu PC em %LocalAppData%\ChainZViewHub.