# Инструкции для ИИ-агентов (VoidGuitar)

## Документация проекта
- **Дорожная карта и задачи для агентов:** [ROADMAP.md](ROADMAP.md)
- **Полное техническое задание (ТЗ):** [docs/SPECIFICATION.md](docs/SPECIFICATION.md)

## Технологический стек
- **Платформа:** `.NET 10.0` (`C# 13`)
- **UI и мобильный клиент:** `.NET MAUI Blazor Hybrid` (`VoidGuitar.Mobile`) + общая библиотека компонентов `Razor Class Library` (`VoidGuitar.UI`)
- **Бизнес-логика и адаптивное обучение:** `VoidGuitar.Core` (`net10.0`)
- **DSP, распознавание нот/аккордов и метроном:** `VoidGuitar.Audio` (`net10.0`)
- **Локальная БД (Offline-First):** `VoidGuitar.Storage` (`SQLite` + `EF Core`)
- **Сервер синхронизации:** `VoidGuitar.Server` (`ASP.NET Core Web API` + `PostgreSQL`)

## Правила разработки для агентов
1. **Формат решения и SDK:** `.NET 10.0`, файл решения — `VoidGuitar.slnx` (формат `.slnx`).
2. **Платформы `VoidGuitar.Mobile`:** Приоритет — мобильный формат (`net10.0-android` + `net10.0-windows10.0.19041.0` активны всегда; `net10.0-ios` и `net10.0-maccatalyst` подключаются условно при сборке на macOS, при этом нативный код `Platforms/iOS` реализуется и поддерживается в репозитории).
3. **Аудиоподсистема и AlphaTab:** Аудиовывод (метроном и синтез примеров аккордов) реализуется нативно на C# (`AudioTrack` / `NAudio` / `AVAudioEngine`) для сэмпл-точной синхронизации и бланкирования кликов микрофона. Табулатуры (`AlphaTab`) строятся гибридно: C# `AlphaTab` для парсинга и метаданных + JS-компонент `AlphaTab` в `BlazorWebView` с компактным локальным SoundFont (`.sf2`) для полностью офлайнового звука.
4. **Изоляция слоёв:** Проекты `VoidGuitar.Core`, `VoidGuitar.Audio`, `VoidGuitar.Storage` и `VoidGuitar.UI` таргетируют чистый `net10.0` и не должны зависеть от платформенных API `.NET MAUI`.
5. **Детерминированное тестирование аудио:** Любой алгоритм DSP (тюнер `YIN`, детектор атаки `Onset`, распознавание аккордов `Chroma`, сэмпл-точный метроном) должен покрываться быстрыми unit-тестами в `VoidGuitar.Audio.Tests` с использованием синтезатора сигнала `GuitarSignalSynthesizer`.
6. **Zero-Allocation в горячем аудио-цикле:** В обработчиках аудиопотока используйте `Span<float>`, `ReadOnlySpan<float>` и `ArrayPool<float>.Shared`.
7. **Фокус на функциональность (этапы T0/T1):** Сейчас дизайн вторичен, главное — рабочая функциональность, корректная логика и удобная мобильная адаптация UI (работа одной рукой, крупная читаемость).
8. **Критерий закрытия задачи:** Задача `TX.Y` в [ROADMAP.md](ROADMAP.md) помечается `[x]` только после того, как `dotnet build VoidGuitar.slnx` и `dotnet test VoidGuitar.slnx` проходят без ошибок.

## Правила версионирования и релизов
1. **Единый источник версий — `version.json`:** Актуальные версии хранятся в [version.json](version.json) в корне репозитория раздельно для каждой платформы (`windows.version` / `windows.tag` и `android.version` / `android.tag` в формате `MAJOR.MINOR.PATCH` и `vMAJOR.MINOR.PATCH`). По этому JSON-файлу в ветке `main` на GitHub работает встроенная автопроверка обновлений в десктопном приложении (`VoidGuitar.Web`) и в мобильном приложении (`VoidGuitar.Mobile`).
2. **Обязательный подъём версии перед каждым релизом:** При подготовке или выполнении нового релиза агент **ОБЯЗАН**:
   - поднять `version` и `tag` в [version.json](version.json) **только для обновляемой платформы** (`windows` для ПК-релиза, `android` для мобильного релиза, либо обе секции сразу при общем релизе);
   - закоммитить обновлённый `version.json` в ветку `main` **до** создания git-тега или запуска релиза;
   - убедиться, что тег релиза `vX.Y.Z` точно совпадает с обновлённым полем `tag` в [version.json](version.json).
3. **Автосборка релизов:**
   - При пуше тега `vX.Y.Z` workflow [.github/workflows/release.yml](.github/workflows/release.yml) собирает и публикует обе платформы сразу (`VoidGuitar-vX.Y.Z-windows-setup.exe` со встроенными `.sf2` из ассета `assets-soundfonts-v1` + подписанный `VoidGuitar-vX.Y.Z-android.apk`).
   - Для релиза только одной платформы используйте `workflow_dispatch` с флагом `windows_only: true` или `android_only: true`.

