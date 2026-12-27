# TruthBullet

Фанатский open-source лаунчер для **Garry's Mod (Shinri Trial)**, написанный на **C# + Avalonia UI (.NET 8)**.

<img width="970" height="633" alt="image" src="https://github.com/user-attachments/assets/4231b012-61fa-4ad4-81e4-04f22b1fc1ee" />

> **Дисклеймер:** это фанатский проект, который я делаю в первую очередь для себя, друзей и просто ради практики в коде. Ни на что официальное не претендую и развивать как большой проект не планирую — просто хобби. При разработке активно помогали нейросети.

## Что умеет
- **Мониторинг 10 лобби Shinri Trial** — опрос напрямую по UDP (`A2S_INFO`), без зависимости от сайта (онлайн, пинг, карта, заполненность).
- **Умная кнопка «Играть»** — автоматически выбирает самое заполненное живое лобби со свободными слотами (либо выбранный вручную сервер).
- **Стабильный вход в GMod** — прямой Steam URI с `+clientport 27006 -novid -condebug`, копирование IP и быстрый реконнект по последнему адресу из `console.log`.
- **Коллекция Мастерской Steam** — проверка уже скачанных аддонов из коллекции `ShinriTrial` (`3863638287`), открытие в Steam и опциональная автоподгрузка недостающих.
- **Встроенное меню для GMod** (`truthbullet_menu.lua`, с бэкапом `menu.lua`) — настройки графики, VSync, мыши, биндов и звука прямо в игре по **`F9`** или **`Shift + Esc`**.
- **Инструменты** — безопасная очистка `garrysmod/download` и `garrysmod/cache` без удаления `addons`, быстрый доступ к папке игры.
- **Кастомизация и допы** — тёмный HUD (`Inter` + `JetBrains Mono`) с настройкой цветов, прозрачности и фона, опциональный генератор `truthbullet.cfg` и кроссплатформенный Discord Rich Presence.

## Плюсы
- **Лёгкий и открытый код** — один автономный `TruthBullet.exe` (~44 МБ, .NET 8 уже внутри), без тяжёлого Electron.
- **Не зависит от сайта** — работает напрямую по UDP и не падает при антибот-защите `shinri-trial.ru`.
- **Бережёт игру** — работает со стандартным Steam-клиентом, бэкапит `menu.lua` и не трогает `addons`.

## Известные проблемы и ограничения
- **Производительность 32-bit GMod:** на стандартной 32-битной ветке в людных лобби возможны просадки. На 64-битной (`x86-64`) лаги пропадают, но сервер Shinri Trial ломает анимации (Т-позы) — это ограничение на стороне сервера.
- **Перехват `Esc`:** сервер подменяет обычный `Esc` своим меню, поэтому меню настроек TruthBullet в игре открывается по **`F9`** или **`Shift + Esc`**.
- **Вес аддонов в коллекции:** Steam Web API не отдаёт размер файлов для unlisted-коллекций (`result: 9`), поэтому вместо размера отображается `—`.
- **Discord Rich Presence:** нужен свой `Discord Application ID` (**Настройки → Система**) и флаг `-condebug`.
- **Сборка и подпись:** готовый билд сейчас собран только под **Windows x64** (код под macOS готов, но не проверялся). Нет цифровой подписи, поэтому Windows SmartScreen может показать предупреждение при первом запуске.

## Скриншоты
<table>
  <tr>
    <td><img width="972" height="634" alt="image" src="https://github.com/user-attachments/assets/9f4e3b2c-bdd5-4d92-b035-3f69c4dc0b0b" /></td>
    <td><img width="971" height="630" alt="image" src="https://github.com/user-attachments/assets/8bebfc81-1fa9-4455-90d9-b92e77d68165" /></td>
  </tr>
  <tr>
    <td><img width="1276" height="769" alt="image" src="https://github.com/user-attachments/assets/50fe32b9-8199-4ac8-914c-60725058e934" /></td>
    <td><img width="974" height="636" alt="image" src="https://github.com/user-attachments/assets/79fef8aa-c005-4043-ad5c-2c02e68467d5" /></td>
  </tr>
</table>

## Скачать
Готовые сборки для **Windows x64** и **macOS (Apple Silicon / Intel)** — в разделе **[Releases](../../releases)**.

### Установка на Windows
1. Скачайте `TruthBullet-v0.1.5-win-x64.zip` и распакуйте архив.
2. Запустите `TruthBullet.exe` (ничего дополнительно устанавливать не нужно.
3. Если **Windows SmartScreen** покажет предупреждение (у open-source приложения нет платной подписи) — нажмите **«Подробнее» → «Выполнить в любом случае»**.

> Если при нажатии «Играть» игра не запускается и Steam зависает: откройте **Настройки → Система**, включите **«Прямой вход (`steam://connect/`)»** и нажмите **«Сохранить»**.

### Установка на macOS
1. Скачайте нужный архив:
   - **Apple Silicon (M1 / M2 / M3 / M4):** `TruthBullet-v0.1.5-osx-arm64.zip`
   - **Intel Mac:** `TruthBullet-v0.1.5-osx-intel64.zip`
2. Распакуйте архив — появится приложение **`TruthBullet.app`**.
3. Если при первом запуске система пишет **«Приложение повреждено»** или **«Не удалось проверить разработчика»**, откройте **Терминал** (`Cmd + Пробел` → `Терминал`) и выполните команду (если приложение лежит в «Загрузках»):

```bash
xattr -cr ~/Downloads/TruthBullet.app && chmod +x ~/Downloads/TruthBullet.app/Contents/MacOS/TruthBullet && codesign --force --deep --sign - ~/Downloads/TruthBullet.app
```

> Если вы уже перетащили `TruthBullet.app` в папку **«Программы»**, замените `~/Downloads/TruthBullet.app` на `/Applications/TruthBullet.app`.

## Лицензия
[MIT](LICENSE)
