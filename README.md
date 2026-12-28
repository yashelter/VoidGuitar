# VoidGuitar

VoidGuitar для телефона объединяет тюнер и метроном. Оба инструмента работают без сети.

[Скачать последнюю версию](https://github.com/yashelter/VoidGuitar/releases/latest) · [История изменений](CHANGELOG.md) · [Развёртывание сервера](docs/SELF_HOSTING.md)

## Как начать

- На Android установите APK из релиза. При запуске откроется тюнер. Для определения высоты звука разрешите доступ к микрофону. Метроном работает без микрофона.

## Сборка решения на Windows

Нужны .NET 10 SDK, рабочие нагрузки MAUI, Android SDK и JDK. Из корня репозитория выполните

```powershell
dotnet workload install maui-android
dotnet build VoidGuitar.slnx
dotnet test VoidGuitar.slnx
```

На macOS дополнительно собирается iOS с Xcode и MAUI iOS. Команда для симулятора приведена в [CI](.github/workflows/ci.yml).

[Сборка релиза](docs/RELEASES.md)
