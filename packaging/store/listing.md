# Microsoft Store listing

Texts to paste into Partner Center (Apps and games > Battery Watts > submission). Screenshots are
in `screenshots/<language>/`, made by `../make-screenshots.ps1`.

## Properties

| Field | Value |
|---|---|
| Category | Utilities & tools |
| Subcategory | — |
| Privacy policy URL | https://github.com/vcasadei/battery-watts/blob/main/docs/PRIVACY.md |
| Website | https://github.com/vcasadei/battery-watts |
| Support contact info | https://github.com/vcasadei/battery-watts/issues |
| Product declarations | Nothing to tick: no personal data, no in-app purchases, no ads |
| System requirements | Minimum: Windows 10 version 1809, x64 or ARM64. Hardware: a laptop battery |

## Age ratings (IARC questionnaire)

Category: *Utility, productivity, communication or other*. Answer **No** to every question
(no violence, no user-generated content, no sharing of location or personal info, no purchases).
Expected rating: 3+ / Livre.

## Submission options: restricted capability `runFullTrust`

> Battery Watts is a desktop app (.NET Framework / Windows Forms) packaged with the Desktop Bridge.
> It runs as a full-trust process to show a notification-area (tray) icon and to read the battery
> driver (IOCTL_BATTERY_QUERY_STATUS), the Windows "Energy Meter" performance counters and the
> NVIDIA NVML library. It does not access the network.

---

## English (en-US)

**Description**

Battery Watts shows, live in the Windows taskbar, how many watts are going into your laptop battery and how many watts your laptop is using.

Two numbers sit in the notification area:
• Green (top): watts charging the battery.
• Red (bottom): watts being used. On battery, it is the whole laptop's power draw, as reported by the battery itself. Plugged in, it is the CPU's power plus the NVIDIA graphics card's, if there is one (Windows has no whole-laptop reading while plugged in).

Hover the icon for details; double-click it for settings: language, update interval (1 to 10 seconds) and Start with Windows.

Light and private:
• About 0.01% CPU.
• No internet access, no data collection, no ads.
• Free and open source (MIT License).

Available in English, Português and Español.

Requirements: a laptop that reports its battery to Windows (most do). The CPU number while plugged in needs an Intel-style energy meter (most Intel laptops; many AMD and ARM laptops don't have one); the GPU is added only for NVIDIA graphics cards.

**What's new in this version**

First Microsoft Store release.

**Product features** (one per line)

Live charging watts and power draw in the taskbar
Whole-laptop power draw on battery
CPU + NVIDIA GPU power while plugged in
Details on hover: input, output and charge
Update every 1, 2, 5 or 10 seconds
Starts with Windows (optional)
English, Português, Español
No internet access, no data collection

**Short description**

Charging watts and power draw, live in the Windows taskbar.

**Search terms** (max 7)

battery
watts
power
charging
laptop
consumption
tray

**Copyright and trademark info**

© 2026 Vitor Casadei. MIT License.

**Screenshots** (in order, with captions)

1. `screenshots/en-US/1-taskbar.png`: Charging and power draw in the taskbar
2. `screenshots/en-US/2-colors.png`: Green charges, red uses
3. `screenshots/en-US/3-settings.png`: Settings

---

## Português (pt-BR)

**Descrição**

O Battery Watts mostra, ao vivo na barra de tarefas do Windows, quantos watts estão entrando na bateria do notebook e quantos ele está gastando.

Dois números ficam na área de notificação:
• Verde (em cima): watts carregando a bateria.
• Vermelho (embaixo): watts sendo gastos. Na bateria, é o consumo do notebook inteiro, informado pela própria bateria. Na tomada, é o consumo do processador mais o da placa de vídeo NVIDIA, se houver (o Windows não informa o consumo total enquanto está na tomada).

Passe o mouse sobre o ícone para ver os detalhes; clique duas vezes para as configurações: idioma, intervalo de atualização (1 a 10 segundos) e iniciar com o Windows.

Leve e privado:
• Cerca de 0,01% de CPU.
• Sem acesso à internet, sem coleta de dados, sem anúncios.
• Gratuito e de código aberto (licença MIT).

Disponível em Português, English e Español.

Requisitos: um notebook que informe a bateria ao Windows (a maioria informa). O número do processador na tomada depende de um medidor de energia no estilo Intel (a maioria dos notebooks Intel; muitos AMD e ARM não têm); a placa de vídeo só entra na conta se for NVIDIA.

**Novidades desta versão**

Primeira versão na Microsoft Store.

**Recursos do produto** (um por linha)

Watts de carga e de consumo ao vivo na barra de tarefas
Consumo do notebook inteiro na bateria
Consumo do processador + placa NVIDIA na tomada
Detalhes ao passar o mouse: entrada, saída e carga
Atualização a cada 1, 2, 5 ou 10 segundos
Inicia com o Windows (opcional)
Português, English, Español
Sem acesso à internet, sem coleta de dados

**Descrição curta**

Watts de carga e de consumo, ao vivo na barra de tarefas do Windows.

**Termos de pesquisa** (máx. 7)

bateria
watts
energia
carregamento
notebook
consumo
bandeja

**Direitos autorais e marcas**

© 2026 Vitor Casadei. Licença MIT.

**Capturas de tela** (nesta ordem, com legendas)

1. `screenshots/pt-BR/1-taskbar.png`: Carga e consumo na barra de tarefas
2. `screenshots/pt-BR/2-colors.png`: Verde carrega, vermelho consome
3. `screenshots/pt-BR/3-settings.png`: Configurações
