# SIGame SelfHost

Неофициальный сервер для игры со своим пакетом `.siq` в доверенной LAN или VPN.
Сервер использует движок SI, предоставляет API v2 и хабы SignalR. Веб-клиент
не входит в репозиторий; без него доступна диагностическая страница `/probe`.

## Запуск в Docker

Нужны Docker с Linux-контейнерами и Compose v2. Из корня репозитория:

```sh
docker compose up -d --build --wait
docker compose logs -f sigame
```

Откройте <http://localhost:5080/probe>. Проверка состояния — `GET /health`.
Для LAN скопируйте [.env.example](.env.example) в `.env`, задайте
`BIND_ADDRESS=0.0.0.0` и `PUBLIC_URL=http://<адрес-сервера>:5080`.
По этому URL сервер выдаёт ссылки на игру и медиа; он должен быть доступен всем участникам.
За HTTPS-прокси оставьте привязку к loopback, задайте внешний HTTPS URL
и настройте прокси на WebSocket и загрузки пакетов до 512 MiB.

## Сборка и запуск без Docker

Нужен .NET 10 SDK. Исходники зависимостей движка уже находятся в репозитории;
для восстановления NuGet-пакетов нужен доступ к NuGet.

```sh
dotnet build SIGame.SelfHost.slnx -c Release
dotnet run --project SelfHost -c Release --no-build -- --urls http://localhost:5080
```

Для публикации бинарников выполните
`dotnet publish SelfHost -c Release -o artifacts/server`.
Запускайте `dotnet SelfHost.dll` из каталога публикации; нужен ASP.NET Core Runtime 10.

## Подключение веб-клиента

Соберите адаптированный SIOnline с поддержкой `selfHosted` отдельно
(`npm ci`, затем `npm run build-prod` в его репозитории).
При запуске вне Docker передайте `--ClientPath /absolute/path/to/SIOnline/dist`
после разделителя `--` или задайте переменную среды `ClientPath`.
Сервер раздаёт `dist` и соседний каталог `assets` с того же origin.

Для Docker добавьте файл `compose.override.yaml` рядом с основным Compose:

```yaml
services:
  sigame:
    volumes:
      - /absolute/path/to/SIOnline/dist:/client/dist:ro
      - /absolute/path/to/SIOnline/assets:/client/assets:ro
```

После перезапуска откройте корневой URL, введите имя и создайте игру
со своим пакетом. Пригласите участников через лобби, ссылку или PIN.

## Проверки и ограничения

```sh
dotnet run --project SelfHost.Smoke -c Release -- --room-lifetime
dotnet run --project SelfHost.Smoke -c Release -- http://localhost:5080
```

Первая команда проверяет закрытие пустых комнат без запуска сервера. Для второй
нужен работающий тестовый сервер с подключённым клиентом; проверка создаёт комнату.

Протокол описан в [API.md](API.md). Внешней авторизации и постоянной базы нет;
комнаты, пакеты и аватарки теряются при перезапуске. Закрытие пустой комнаты
происходит примерно через пять минут. Используйте сервер в доверенной сети.

## Лицензия

Сервер — [MIT](LICENSE). Каталог [SI](SI/) содержит необходимые проекты
[VladimirKhil/SI](https://github.com/VladimirKhil/SI) из ревизии
`9d3f9dc874ffe0af13bf8e9f22bd347a0e6e1a05` с [исходной лицензией MIT](SI/LICENSE).
Отдельно распространяемый SIOnline остаётся под GPLv3; лицензия сервера
не распространяется на веб-клиент.
