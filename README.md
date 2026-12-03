# SIGame SelfHost

Неофициальный сервер для игры со своим пакетом `.siq` в доверенной LAN или VPN.
Сервер использует движок SI, предоставляет API v2 и хабы SignalR. Адаптированный веб-клиент включён в репозиторий; без его сборки доступна диагностическая страница `/probe`.

## Запуск в Docker

Нужны Docker с Linux-контейнерами и Compose v2. Из корня репозитория:

```sh
docker compose up -d --build --wait
docker compose logs -f sigame
```

Compose собирает сервер и клиент из исходников. Откройте <http://localhost:5080> для игры или <http://localhost:5080/probe> для диагностики. Проверка состояния — `GET /health`.
Для LAN скопируйте [.env.example](.env.example) в `.env`, задайте
`BIND_ADDRESS=0.0.0.0` и `PUBLIC_URL=http://<адрес-сервера>:5080`.
По этому URL сервер выдаёт ссылки на игру и медиа; он должен быть доступен всем участникам.
За HTTPS-прокси оставьте привязку к loopback, задайте внешний HTTPS URL
и настройте прокси на WebSocket и загрузки пакетов до 512 MiB.

## Сборка и запуск без Docker

Нужен .NET 10 SDK. Исходники зависимостей движка уже находятся в репозитории;
для восстановления NuGet-пакетов нужен доступ к NuGet. Для клиента нужен Node.js 24.

```sh
cd SIOnline
npm ci
npm run build-prod
cd ..
dotnet build SIGame.SelfHost.slnx -c Release
dotnet run --project SelfHost -c Release --no-build -- --urls http://localhost:5080
```

Для публикации бинарников выполните
`dotnet publish SelfHost -c Release -o artifacts/server`.
Запускайте `dotnet SelfHost.dll` из каталога публикации; нужен ASP.NET Core Runtime 10.

## Веб-клиент

Сервер автоматически находит сборку в соседнем каталоге `SIOnline/dist`.
Параметр `ClientPath` позволяет указать абсолютный путь к другой сборке;
каталог `assets` должен находиться рядом с `dist`. Docker уже включает оба каталога.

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
Включённый адаптированный [SIOnline](https://github.com/VladimirKhil/SIOnline) распространяется под [GPLv3](SIOnline/LICENSE); лицензия сервера
не распространяется на веб-клиент.
