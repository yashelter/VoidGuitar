# VoidGuitar

Тренажёр для гитаристов на Windows и Android. Можно заниматься без подключения к сети, проверять сыгранные аккорды через микрофон или аудиоинтерфейс и отслеживать прогресс по дням.

[Скачать последнюю версию](https://github.com/yashelter/VoidGuitar/releases/latest) · [История изменений](CHANGELOG.md) · [Развёртывание сервера](docs/SELF_HOSTING.md)

## Как начать

1. Установите APK на Android. Установщик для Windows x64 доступен в [выпуске 1.0.0](https://github.com/yashelter/VoidGuitar/releases/tag/v1.0.0).
2. В настройках выберите источник звука и проверьте уровень сигнала. Для ручного подтверждения микрофон не требуется.
3. Настройте гитару в тюнере. На главной странице выберите продолжительность занятия или откройте тренажёр аккордов и переходов.

В библиотеке доступны 35 аккордов, упражнения, уроки теории и проигрыватель табулатур AlphaTab. Расписание повторений учитывает ошибки, подсказки и скорость ответа. Прогресс хранится локально в SQLite. Для обмена между устройствами можно подключить собственный сервер.

## Сборка на Windows

Нужны .NET 10 SDK, рабочие нагрузки MAUI, Android SDK и JDK. Из корня репозитория выполните

```powershell
dotnet workload install maui-android maui-windows
dotnet build VoidGuitar.slnx
dotnet test VoidGuitar.slnx
```

Проект клиента находится в `src/VoidGuitar.Mobile`. На macOS для iOS и Mac Catalyst нужны Xcode и соответствующие рабочие нагрузки MAUI. Примеры команд для симулятора и Mac Catalyst приведены в [CI](.github/workflows/ci.yml).

[Техническое задание](docs/SPECIFICATION.md) · [Дорожная карта](ROADMAP.md) · [Сборка релиза](docs/RELEASES.md)
