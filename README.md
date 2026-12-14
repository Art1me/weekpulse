<div align="center">

<h1>WeekPulse</h1>

<p>
  <strong>Виджет рабочего стола, недельный планировщик, расписание ТПУ и Android-клиент в стиле Glassmorphism</strong>
</p>

<p>
  <a href="https://github.com/Art1me/weekpulse/releases/latest">
    <img src="https://img.shields.io/github/v/release/Art1me/weekpulse?style=for-the-badge&color=7C5CFA&label=Release" alt="Latest Release" />
  </a>
  <img src="https://img.shields.io/badge/Windows-10%20%2F%2011-0078D6?style=for-the-badge&logo=windows&logoColor=white" alt="Windows 10/11" />
  <img src="https://img.shields.io/badge/Android-APK-3DDC84?style=for-the-badge&logo=android&logoColor=black" alt="Android APK" />
  <img src="https://img.shields.io/badge/.NET%208-WPF-512BD4?style=for-the-badge&logo=dotnet&logoColor=white" alt=".NET 8 WPF" />
  <img src="https://img.shields.io/badge/Flutter-Mobile-02569B?style=for-the-badge&logo=flutter&logoColor=white" alt="Flutter" />
</p>

<p>
  <a href="#ключевые-возможности">Возможности</a> ·
  <a href="#галерея-интерфейса">Скриншоты</a> ·
  <a href="#скачать-и-установить">Скачать</a> ·
  <a href="#горячие-клавиши">Горячие клавиши</a> ·
  <a href="#технологии-и-сборка">Сборка</a>
</p>

<br />

<img src="docs/screenshots/hero-showcase.png" alt="WeekPulse — десктопный виджет, полный планировщик и Android-клиент" width="100%" />

</div>

---

## Ключевые возможности

<table>
  <tr>
    <td width="50%" valign="top">
      <h3>🪟 Нативный виджет на рабочий стол</h3>
      <ul>
        <li>Закрепляется поверх обоев под обычными окнами и уходит в системный трей.</li>
        <li>Живой статус <strong>«СЕЙЧАС»</strong> с прогресс-баром текущей пары или дела.</li>
        <li>Круговой индикатор прогресса <strong>«Фокус недели»</strong> и быстрое раскрытие плана дня.</li>
        <li>Плавные hover-анимации, выбор прозрачности и переключение <strong>Тёмного / Светлого стекла</strong>.</li>
      </ul>
    </td>
    <td width="50%" valign="top">
      <h3>📅 Поминутная неделя и расписание ТПУ</h3>
      <ul>
        <li>Полная 7-дневная сетка <strong>Пн–Вс</strong> с точным позиционированием слотов по минутам.</li>
        <li><strong>«Режим редактирования»</strong> для перетаскивания блоков и изменения длительности.</li>
        <li>Встроенный импорт расписания <strong>ТПУ</strong> (выбор инженерной школы, курса и группы) + авточётность недель.</li>
        <li>Кнопка <strong>«Текущий день»</strong> для мгновенного возврата к сегодняшней дате.</li>
      </ul>
    </td>
  </tr>
  <tr>
    <td width="50%" valign="top">
      <h3>🗂️ Тематические доски и вложения</h3>
      <ul>
        <li>Доски по категориям <strong>Учёба</strong>, <strong>Работа</strong> и <strong>Личное</strong> с пастельными стикерами.</li>
        <li>Приоритеты задач (<code>★</code>), прикрепление файлов (<code>📎</code>) к лабораторным и парам.</li>
        <li>Отправка задачи в недельный список одним кликом (<code>→нед</code>).</li>
      </ul>
    </td>
    <td width="50%" valign="top">
      <h3>📱 Android-клиент и облачная синхронизация</h3>
      <ul>
        <li>Двусторонняя синхронизация досок, задач, фокуса, слотов и расписания между ПК и телефоном.</li>
        <li>Локальное хранилище <strong>SQLite</strong> на смартфоне — полное расписание доступно офлайн.</li>
        <li>Отдельное окно входа и регистрации при первом запуске (можно продолжить и локально без аккаунта).</li>
      </ul>
    </td>
  </tr>
</table>

---

## Галерея интерфейса

### Компактный виджет рабочего стола (`Тёмное стекло` / `Светлое стекло`)

<div align="center">
<table>
  <tr>
    <td align="center" width="50%">
      <img src="docs/screenshots/desktop-widget-dark.png" alt="WeekPulse Widget — Dark Glass" width="380" />
      <br />
      <sub><strong>Тёмное стекло</strong> — для вечерней работы и контрастных обоев</sub>
    </td>
    <td align="center" width="50%">
      <img src="docs/screenshots/desktop-widget-light.png" alt="WeekPulse Widget — Light Glass" width="380" />
      <br />
      <sub><strong>Светлое стекло</strong> — мягкий матовый градиент под светлый рабочий стол</sub>
    </td>
  </tr>
</table>
</div>

### Полный планировщик (Windows)

#### 1. Недельная сетка (`Пн–Вс`) и «Фокус недели»
Поминутный таймлайн с учебными парами и личными слотами, индикатор текущего времени и боковая панель главных задач недели.

<p align="center">
  <img src="docs/screenshots/desktop-week-dark.png" alt="Недельная сетка WeekPulse" width="96%" />
</p>

#### 2. Доски задач и проектов
Фильтрация по группам (`Все доски`, `Учёба`, `Работа`, `Личное`), быстрый перенос на неделю и прикрепление файлов.

<p align="center">
  <img src="docs/screenshots/desktop-boards-dark.png" alt="Доски задач WeekPulse" width="96%" />
</p>

#### 3. Экран «Сегодня» и аналитика нагрузки
Кольцо выполнения недельных целей, счётчик срочных задач, график нагрузки по дням и хронология сегодняшнего дня.

<p align="center">
  <img src="docs/screenshots/desktop-today-dark.png" alt="Обзор дня WeekPulse" width="96%" />
</p>

#### 4. Стартовое окно входа и синхронизации
При первом запуске (или по флагу `--auth`) можно сразу войти в единый аккаунт для ПК и телефона либо продолжить локально.

<p align="center">
  <img src="docs/screenshots/desktop-auth.png" alt="Окно авторизации WeekPulse" width="560" />
</p>

### Мобильная версия для Android (Flutter)

<p align="center">
  <img src="docs/screenshots/mobile-showcase.png" alt="Экраны Android-приложения WeekPulse: Сегодня, Неделя, Доски, Профиль" width="100%" />
</p>

---

## Скачать и установить

Дополнительные среды выполнения (`.NET Runtime` и др.) не требуются — все сборки самодостаточны и публикуются на странице [GitHub Releases](https://github.com/Art1me/weekpulse/releases/latest).

| Платформа | Формат | Прямая ссылка | Примечание |
| :--- | :--- | :--- | :--- |
| **Windows 10 / 11** | Установщик | [**WeekPulseSetup.exe**](https://github.com/Art1me/weekpulse/releases/latest/download/WeekPulseSetup.exe) | Ярлыки + автозапуск с Windows (без прав администратора) |
| **Windows 10 / 11** | Portable ZIP | [**WeekPulse-Portable-win-x64.zip**](https://github.com/Art1me/weekpulse/releases/latest/download/WeekPulse-Portable-win-x64.zip) | Распакуйте и запускайте `WeekPulse.exe` напрямую |
| **Android** | APK | [**WeekPulse-android.apk**](https://github.com/Art1me/weekpulse/releases/latest/download/WeekPulse-android.apk) | Нативное приложение с офлайн-SQLite и облачной синхронизацией |

### Установка

- **Windows:** запустите `WeekPulseSetup.exe` и выберите нужные опции (автозапуск с системой, ярлык). При первом запуске можно войти/зарегистрироваться для синхронизации со смартфоном или выбрать **«Продолжить локально без аккаунта»**.
- **Android:** установите `WeekPulse-android.apk` прямо на смартфоне или через ADB:
  ```powershell
  adb install -r WeekPulse-android.apk
  ```

---

## Горячие клавиши

### Windows Desktop

| Сочетание | Действие |
| :--- | :--- |
| `Win + Alt + W` *(резерв `Alt + Shift + W`)* | Показать / переключить **Компактный виджет ↔ Полное окно** |
| `1` / `2` / `3` | Переключить вкладки **Неделя** / **Доски** / **Сегодня** |
| `Esc` | Отменить перенос блока или свернуть полное окно в компактный виджет |

### Полезные ключи запуска (`WeekPulse.exe`)

- `--auth` — принудительно открыть окно входа/регистрации;
- `--db <путь>` — запустить клиент с отдельной локальной SQLite-базой.

---

## Технологии и сборка

| Компонент | Стек |
| :--- | :--- |
| **Windows-клиент и виджет** | `C#`, `.NET 8`, `WPF` (Glassmorphism + Win32 `WorkerW` / горячие клавиши трея), `Microsoft.Data.Sqlite` |
| **Мобильный клиент (Android)** | `Flutter` (Material 3), `sqflite`, `http`, двусторонняя delta-синхронизация |
| **Локальное хранилище** | `SQLite` в режиме `WAL` (независимая офлайн-работа на обоих устройствах) |
| **CI / Релизы** | Автоматическая сборка Windows + Android и публикация релиза через [GitHub Actions](.github/workflows/release.yml) |

<details>
<summary><strong>Сборка и тестирование из исходников (для разработчиков)</strong></summary>

```powershell
# Windows: unit-тесты + автономный WeekPulseSetup.exe и portable zip в dist\
powershell -ExecutionPolicy Bypass -File .\build_release.ps1

# Android (Flutter): анализ + widget-тесты
cd .\mobile
flutter pub get
flutter analyze
flutter test
```

При отправке Git-тега формата `v*` (например, `v1.1.1`) workflow [`.github/workflows/release.yml`](.github/workflows/release.yml) автоматически тестирует оба клиента и прикрепляет `WeekPulseSetup.exe`, `WeekPulse-Portable-win-x64.zip` и `WeekPulse-android.apk` к GitHub Release.

</details>
