# Контракт SIGame: извлечённый API и поддержка прототипа

Источники: [GameServerClient.ts](../SIOnline/src/client/GameServerClient.ts), [SIHostClient.ts](../SIOnline/src/client/SIHostClient.ts),
[DTO TypeScript](../SIOnline/src/client/contracts), [новые DTO](../SIOnline/src/client/models), [DTO C#](../SI/src/Common/SI.GameServer.Contract).
Описание основано на локальной версии исходников; детали серверной реализации официального сервиса из клиента восстановить нельзя.

## HTTP

JSON HTTP-полей — camelCase. Перечисления принимаются строками; числовые значения поддерживает стандартный JSON-конвертер .NET.

| Метод | Путь | Ответ | Прототип |
|---|---|---|---|
| GET | `/api/v1/info/bots` | `string[]` | Пустой список, боты не поддерживаются |
| GET | `/api/v1/info/host` | `HostInfo` | Да, `contentInfos`/`storageInfos` пусты |
| GET | `/api/v1/info/storage-filter/{id}` | `{packages, tags}` | Пустые фильтры |
| GET | `/api/v1/games?pin={pin}` | `{hostUri, gameId}`, 404 при отсутствии | Да |
| POST | `/api/v1/games` | `RunGameResponse` | Нет |
| POST | `/api/v1/games/auto` | `RunGameResponse` | Нет |
| POST | `/api/v2/games` | 201 `{hostUri, gameId, isHost}`; 400 `{code}` | Да, локальные пакеты |

`HostInfo`: `name`, `host`, `siHosts: Record<string,string>`, `port`, `contentPublicBaseUrls: string[] | null`,
`license`, `maxPackageSizeMb`, `contentInfos`, `storageInfos`.

`RunGameRequest2`:

```json
{
  "roomSettings": {
    "hostName": "Host",
    "showman": { "name": "Host", "type": "Human", "gender": "Male", "avatarUri": "" },
    "players": [{ "name": "", "type": "Human", "gender": "Male", "avatarUri": "" }],
    "name": "Friends", "password": "", "voiceChatUri": "",
    "isPrivate": false, "isAutomatic": false
  },
  "rulesSettings": { "preloadRoundContent": false },
  "timeSettings": {},
  "language": "ru-RU",
  "packageInfo": { "type": "LibraryItem", "uri": "UPLOAD_ID" },
  "computerAccounts": []
}
```

Полные правила/таймеры: [RulesSettings.cs](../SI/src/SICore/SI.Contracts/RulesSettings.cs), [TimeSettings.cs](../SI/src/SICore/SI.Contracts/TimeSettings.cs).
Пропущенные настройки используют значения движка по умолчанию. `language`: `ru-RU` или `en-US`. Внешние URL пакетов не загружаются.
В официальном контракте `packageInfo` также содержит `contentServiceUri`, `secret`, `source`; эти механизмы здесь не реализованы.

### Дополнительные локальные endpoints

- `GET /health` → `{status: "ok", prototype: true}`.
- `GET /api/si/servers/` → `[{uri, protocolVersion: 2}]`; это наша точка discovery, её путь выбирает конфигурация клиента.
- `POST /api/local/packages` — **сырое содержимое .siq**, не multipart, до 512 MiB (до 2 GiB после распаковки); ответ `{packageId}`. Этот ID передаётся в `packageInfo.uri`.
- `POST /api/local/avatars` — сырые PNG/JPEG до 1 MiB; ответ `{uri}`. Дедупликация по SHA-256, до 256 разных изображений в памяти.
- `GET /avatars/{id}` — изображение с MIME по сигнатуре файла. Клиент повторно загружает сохранённую аватарку при подключении и передаёт её URI движку командой `AVATAR`.
- `POST /api/local/games/{id}/pin`, тело `{password}` → `{pin}`. Не публикуется в списке комнат.
- `GET /media/{packageId}/{path}` — только `Images/`, `Audio/`, `Video/`, `Html/`. `content.xml` с ответами недоступен.
  HTML-вопросы получают CSP sandbox с разрешёнными скриптами, стилями и медиа, но без `allow-same-origin`:
  они могут работать интерактивно и обмениваться `postMessage` с клиентом, не получая доступ к его DOM и хранилищу.

## SignalR

Пустые комнаты автоматически удаляются через 5 минут после создания или ухода последнего участника. Учитываются все подключения, включая зрителей. При успешном входе таймер отменяется. Фоновая проверка выполняется каждые 5 секунд. Публичное лобби получает `GameDeleted(gameId)`; комната перестаёт находиться по ID и PIN. Приватные комнаты удаляются без публикации события в общем лобби.

Хабы поддерживают negotiate и WebSocket. Клиент SIOnline выбирает `messagepack`.
**Регистр ключей важен:** аргументы/результаты SignalR используют PascalCase, в отличие от HTTP.

### `/sionline`

Клиент → сервер: `GetGamesSlice(fromId: number)` → `{Data: GameInfo[], IsLastSlice: boolean}`.
Прототип отдаёт одну страницу комнат с ID >= `fromId`, без приватных комнат.

Сервер → клиент:

- `GameCreated(GameInfo)`;
- `GameChanged(GameInfo)`;
- `GameDeleted(gameId: number)` — найден в контракте, но в прототипе не посылается: отдельного удаления комнаты пока нет.

`GameInfo`: `HostUri`, `GameID`, `GameName`, `Language`, `Mode` (`Tv` для классической игры), `Owner`, `PackageName`, `PasswordRequired`,
`Persons`, `ProgressCurrent`, `ProgressTotal`, `RealStartTime`, `Rules`, `Stage`, `StageName`, `Started`, `StartTime`.
`PersonInfo`: `IsOnline`, `Name`, `Role`, `AuthSource`, `UserId`. Для локальных участников `AuthSource`/`UserId` пустые.

### `/sihost`

Клиент → сервер:

- `TryGetGameInfo(gameId: number)` → `GameInfo | null`;
- `JoinGame2(request)` → строковый код результата;
- `SendMessage(message)` → успешное завершение или SignalR error.

```json
{
  "GameId": 1,
  "UserName": "Player",
  "Role": "Player",
  "Sex": "Male",
  "Password": "",
  "Pin": null,
  "AuthorizationMode": "None"
}
```

`Role`: `Viewer`, `Player`, `Showman`. `Sex`: `Male`, `Female`.
Коды результата включают `Success`, `GameNotFound`, `WrongPassword`, `NameIsOccupied`, `PlaceIsOccupied`,
`FreePlaceNotFound`, `Forbidden`, `ForbiddenRole`, `InvalidRole`, `InvalidUserName` и `AuthorizationModeNotSupported`.
Полный исходный список: [JoinGame2Result.ts](../SIOnline/src/client/contracts/JoinGame2Result.ts).

```json
{
  "Text": "CHOICE\n0\n0",
  "IsSystem": true,
  "Sender": "Player",
  "Receiver": "@"
}
```

`@` — движок, `*` — все участники. Прототип заменяет `Sender` именем, привязанным к соединению.
Чат (`IsSystem: false`) передаётся другим участникам отдельно от движка.

Сервер → клиент:

- `Receive({Text, IsSystem, Sender})`;
- `Disconnect()`;
- `GamePersonsChanged(gameId, PersonInfo[])`.

## Вложенный игровой протокол

Системное `Text` состоит из имени команды и аргументов, разделённых **LF**.
Например: `INFO`, `READY\n+`, `START`, `CHOICE\n0\n0`, `I\n0`, `ANSWER\n4`, `ISRIGHT\n+\n1`, `PAUSE\n+`.
Это примеры формы, а не гарантия допустимости команды в любой момент: роль и стадию проверяет движок.

Полный список исходящих команд: [Messages.ts](../SIOnline/src/client/game/Messages.ts).
Код, задающий аргументы: [GameClient.ts](../SIOnline/src/client/game/GameClient.ts).
Серверные сообщения: [GameMessages.ts](../SIOnline/src/client/game/GameMessages.ts).
Обработчик клиента: [messageProcessor.ts](../SIOnline/src/logic/messageProcessor.ts).
Документация движка: [GAME_AGENT_DOCUMENTATION.md](../SI/src/SICore/SICore/GAME_AGENT_DOCUMENTATION.md).

Прототип пропускает известные команды из списка клиента, а внутренние/устаревшие `CONNECT`, `DISCONNECT` отвергает.
Дальнейшую обработку `INFO`, раундов, вопросов, ответов, ставок, правил и таймеров выполняет оригинальный движок.

## Адаптированный SIOnline

Сервер раздаёт собранный `SIOnline/dist` и подменяет `/config.js` конфигурацией `selfHosted: true`,
`serverUri: window.location.origin`, без discovery официальных серверов, статистики и реестра приложений.
При необходимости путь к сборке задаётся параметром `--ClientPath` (по умолчанию соседний `SIOnline/dist`).

В локальном режиме клиент допускает пустой `contentInfos`, использует `/api/local/packages`, создаёт игру через v2
и преобразует ответ к существующему сценарию входа. V2-коды ошибок в нашем HTTP-ответе числовые, как в TypeScript enum клиента.
Без `selfHosted` поведение SIOnline и создание игры по v1 сохраняются.

`GET /` — игровое приложение; `GET /probe` — диагностический интерфейс. SPA-маршруты возвращают клиентский index.
SIContent/SIStorage API и создание по v1 на нашем сервере по-прежнему не реализованы.
