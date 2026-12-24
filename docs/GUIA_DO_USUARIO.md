# Battery Watts — Guia do usuário

*English: [USER_GUIDE.md](USER_GUIDE.md)*

O Battery Watts coloca um pequeno ícone ao lado do relógio do Windows que mostra, em tempo real, quanta energia está **entrando** na bateria do laptop e quanta está sendo **gasta**.

## Sumário

1. [Requisitos](#1-requisitos)
2. [Instalação](#2-instalação)
3. [Como ler o ícone](#3-como-ler-o-ícone)
4. [Configurações](#4-configurações)
5. [Dicas de uso](#5-dicas-de-uso)
6. [Solução de problemas](#6-solução-de-problemas)
7. [Atualizar](#7-atualizar)
8. [Desinstalar](#8-desinstalar)
9. [Privacidade](#9-privacidade)

## 1. Requisitos

- Um **laptop** (ou tablet) com **Windows 10 ou Windows 11**.
- Mais nada: sem instalador, sem baixar .NET, sem precisar de administrador.

Num PC de mesa sem bateria ele abre, mas não há o que mostrar (o ícone fica `--`).

## 2. Instalação

1. Abra a página **Releases** do projeto no GitHub e baixe o **`BatteryWatts.exe`**.
2. Crie uma pasta fixa, por exemplo:
   `C:\Users\<você>\AppData\Local\Programs\BatteryWatts\`
   (digite `%LOCALAPPDATA%\Programs` na barra de endereço do Explorer para chegar lá).
3. Mova o `BatteryWatts.exe` para essa pasta e dê dois cliques nele.
4. **"O Windows protegeu o computador"**: o programa não tem assinatura digital (o certificado é pago), então o SmartScreen avisa. Clique em **Mais informações → Executar assim mesmo**. Isso só acontece na primeira vez.
5. O ícone aparece ao lado do relógio. Dê dois cliques nele e marque **Iniciar com o Windows** se quiser que ele abra sozinho.

> Se ativar *Iniciar com o Windows*, não deixe o arquivo na pasta Downloads: se depois você apagar ou mover o arquivo, a inicialização automática para de funcionar. Se mover, basta abrir o programa uma vez no lugar novo; ele atualiza a inicialização sozinho.

## 3. Como ler o ícone

O ícone mostra dois números, em watts, com uma casa decimal (sem ela a partir de 100 W, para os números continuarem legíveis):

![Battery Watts na barra de tarefas](images/tray.png)

- **Verde (em cima):** energia **entrando** na bateria (aqui, 30,9 W).
- **Vermelho (embaixo):** energia sendo **gasta** (aqui, 17,6 W).

Passe o mouse sobre o ícone para ver os mesmos números com a unidade, o que o vermelho está medindo e a carga:

```
Entrando: 6,3 W | Gastando: 22,5 W (só CPU) | 99%
```

### O que o número vermelho significa

Este é o ponto mais importante:

| Situação | Número vermelho | Precisão |
|---|---|---|
| **Na bateria** (fora da tomada) | Consumo do **laptop inteiro** | Exato: é o que a própria bateria informa |
| **Na tomada** | Consumo do **processador**, mais a **placa de vídeo NVIDIA** se o laptop tiver uma (dica: *CPU+GPU*) | O total real é maior: tela, SSD, Wi-Fi, USB etc. ficam de fora |

O Windows não mede o consumo do laptop inteiro enquanto o carregador está ligado, então o processador e a placa de vídeo são os melhores dados disponíveis. Quando a placa NVIDIA não tem nada para fazer, ela fica desligada e conta como 0 W.

### Situações comuns

| Você vê | Significa |
|---|---|
| Verde `0,0` na tomada | Bateria cheia (ou carga pausada pelo modo de conservação da bateria). O carregador alimenta o laptop direto. |
| Verde baixo (ex.: `3,0`) na tomada | Bateria quase cheia: a carga desacelera de propósito perto de 100%. |
| Verde `0,0` e vermelho alto, fora da tomada | Normal: funcionando na bateria. |
| Vermelho `--` na tomada | O processador não informa consumo ao Windows (comum em laptops AMD e ARM). Tire da tomada para ver o consumo total. |
| Os dois `--` em cinza | Nenhuma bateria encontrada. |
| `?` | O Windows não conseguiu ler a bateria desta vez. Normalmente se resolve na próxima atualização. |

## 4. Configurações

Abra com **dois cliques no ícone**, ou **botão direito → Configurações...**. Abrir o `BatteryWatts.exe` de novo com ele já rodando também abre as configurações.

<img src="images/settings-pt.png" alt="Janela de configurações" width="416">

| Opção | O que faz |
|---|---|
| **Idioma** | *Automático* segue o idioma do Windows. Ou escolha English, Português ou Español. A janela muda de idioma assim que você escolhe. |
| **Atualizar a cada** | 1, 2 (padrão), 5 ou 10 segundos. Mais curto responde mais rápido; o programa é leve de qualquer jeito. |
| **Iniciar com o Windows** | Abre o programa quando você entra no Windows. Não precisa de administrador. |
| **Sempre mostrar o ícone na barra de tarefas** | *(só Windows 11, ligado por padrão)* Mantém o ícone ao lado do relógio, em vez de escondido na setinha **^**. |

Clique em **Salvar** para aplicar. As configurações ficam em `%APPDATA%\BatteryWatts\settings.ini`.

## 5. Dicas de uso

- **Meu carregador é forte o suficiente?** Tire da tomada e veja o vermelho (consumo do laptop). Ligue na tomada com a bateria bem abaixo de 80%: o verde é o que chega na bateria. Se o verde fica perto de zero com o laptop trabalhando pesado, o carregador é fraco para esse uso.
- **O que está gastando minha bateria?** Fora da tomada, observe o vermelho enquanto abre e fecha programas. Diminua o brilho da tela ou feche abas pesadas do navegador e veja o número cair.
- **Bateria parada em 80%?** Muitos laptops têm um "modo de conservação da bateria" que para a carga antes. O verde fica `0,0`; é escolha do laptop, não defeito.

## 6. Solução de problemas

**Não vejo o ícone.**
- Windows 11: abra as Configurações, confira se *Sempre mostrar o ícone na barra de tarefas* está marcado e salve. Se continuar escondido, saia e entre de novo na sua conta.
- Windows 10: clique na setinha **^** ao lado do relógio e arraste o ícone para a barra.
- Confira se o programa está aberto: procure *BatteryWatts* no Gerenciador de Tarefas. Se não estiver, abra o `BatteryWatts.exe` de novo.

**Os números ficam sempre em `0,0`.**
Alguns laptops não informam a taxa de carga/descarga ao Windows. Para conferir, abra o PowerShell e rode:
```powershell
Get-CimInstance -Namespace root\wmi -ClassName BatteryStatus | Select ChargeRate, DischargeRate
```
Se os dois forem sempre `0`, o laptop não fornece esses dados e o Battery Watts não tem como mostrá-los.

**Não inicia com o Windows.**
Abra as Configurações, desmarque e marque *Iniciar com o Windows* de novo e salve. Confira também no Gerenciador de Tarefas → *Aplicativos de inicialização*: o *BatteryWatts* precisa estar *Habilitado*.

**O Windows Defender ou antivírus bloqueou.**
Programas novos e sem assinatura às vezes são sinalizados. Você pode compilar o exe a partir do código-fonte (veja a [documentação técnica](TECHNICAL.md#build)) e comparar.

## 7. Atualizar

1. Botão direito no ícone → **Sair**.
2. Substitua o `BatteryWatts.exe` pela versão nova, na mesma pasta.
3. Abra de novo. Suas configurações são mantidas.

## 8. Desinstalar

1. Abra as Configurações, desmarque **Iniciar com o Windows** e salve.
2. Botão direito no ícone → **Sair**.
3. Apague o `BatteryWatts.exe` e a pasta `%APPDATA%\BatteryWatts`.

## 9. Privacidade

O Battery Watts não acessa a internet, não coleta dados e não envia nada para lugar nenhum. Ele só lê do Windows os valores de energia da bateria, do processador e da placa de vídeo, e grava o próprio arquivo de configurações.
