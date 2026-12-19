# Воспроизведение тестов самостоятельно

В репозиторий **не входят** игровые файлы SCP:SL (дистрибутив Northwood Studios /
Steam — их публикация на GitHub нарушает права правообладателя и правила GitHub).
Вместо этого — полный набор, чтобы поднять тестовую среду за пару минут.

## 1. Скачать выделенный сервер (анонимно, бесплатно)

Нужен [DepotDownloader](https://github.com/SteamRE/DepotDownloader/releases)
(самодостаточный бинарь, `DepotDownloader` / `DepotDownloader.exe`).

```bash
# Публичная ветка — это и есть 14.2.9 (наш целевой таргет):
./DepotDownloader -app 996560 -os linux -dir scpsl_server -anonymous

# Ветка public-beta (нужна только для теста спавна через официальный релиз MER):
./DepotDownloader -app 996560 -branch public-beta -os linux -dir scpsl_beta -anonymous
```

Windows: `-os windows`. Игровые DLL лежат в `SCPSL_Data/Managed/`.

## 2. Запустить сервер вручную (Linux, без LocalAdmin)

```bash
HOME=/path/к/домашней/папке ./SCPSL.x86_64 -nographics -stdout -port7777
```

**Важные детали (проверено на 14.2.9):**
- `-nographics` — без него игра не считает запуск «dedicated» и сразу выходит;
- `-port7777` — порт **одним токеном** (именно так парсит `ServerStatic.ProcessServerArgs`);
  без порта — «"-port" argument is required… Aborting startup»;
- `-stdout` — иначе `ServerOutput == null` и снова выход;
- для интерактивной консоли можно использовать `tools/server-runner/run_server_pty.py`
  (Linux, pty): `python3 run_server_pty.py <сек> <лог> "<команда1>,<команда2>"`.

На Windows всё это делает официальный LocalAdmin.

## 3. Установить плагин и схематик

См. README, раздел 2. Кратко:

```
<домашняя папка>/.config/SCP Secret Laboratory/LabAPI/
├── plugins/global/ExplosiveBelt.dll
├── configs/<MER|ProjectMER>/Schematics/explosive_belt/explosive_belt.json
└── dependencies/global/   (0Harmony.dll, Utf8Json.dll — если их требует ваш MER)
```

## 4. Ожидаемые логи при старте

```
[INFO] [LabApi] [LOADER] Successfully loaded Explosive Belt
[INFO] [ExplosiveBelt] ProjectMER подключён: MER (...), метод SpawnSchematic(String, Vector3, Quaternion).
[INFO] [LabApi] [LOADER] Successfully enabled 'Explosive Belt', Version: 1.0.0.0, ...
```

Без MER — вместо второй строки будет
`[WARN] [ExplosiveBelt] ProjectMER (MapEditorReborn) не установлен или не загружен…`,
а `.belt` не будет расходовать гранаты.

## 5. Проверка регистрации команд (CommandProbe)

`tools/CommandProbe/` — отдельный диагностический плагин (собрать аналогично основному,
ссылки на `SCPSL_Data/Managed`). Ставится рядом с ExplosiveBelt, при старте пишет:

```
[PROBE] RESULT-CMD=OK: 'belt' и 'det' зарегистрированы в DotCommandHandler
[PROBE] RESULT-DOT=OK: ни одно имя не начинается с '.'
```

Это подтверждает, что команды видит штатный обработчик клиентских команд игры —
игрок наберёт их в клиентской консоли (с точкой: `.belt`, `.det`).

## 6. Тест спавна MER (BetaSpawnProbe)

`tools/BetaSpawnProbe/` — плагин, который на ожидании игроков спавнит схематик
через `ObjectSpawner.SpawnSchematic`, логирует число блоков и уничтожает его.
Предназначен для **beta-сервера** (официальный релиз MER 2026.12.14.1 собран под
public-beta: ему нужны `DigitalDust`/`Northwood.SCPSL`).

Ожидаемый вывод:

```
[BSPAWN] RESULT=OK: type=MER.Features.Objects.SchematicObject name=CustomSchematic-explosive_belt children=13 ...
[BSPAWN] DESTROY=OK: ...
```

**Примечание:** в нашей песочнице beta-сервер нестабилен — падал/зависал при
генерации карты (ошибки `HDAdditionalLightData` из-за вырезанных шейдеров в
headless-сборке). На нормальной машине/в Docker-образах SCP:SL beta работает
штатно. На публичном 14.2.9 используйте вашу рабочую сборку MER — мост плагина
находит её рефлексией (проверено: лог `ProjectMER подключён: …`).

## 7. Боевая приёмка (2 клиента)

Полный чек-лист — README, раздел 4 («НЕ проверено»): `.belt` надеть/снять,
видимость пояса вторым игроком, `.det`, смерть, одновременные события,
полный инвентарь, дисконнект/конец раунда.
