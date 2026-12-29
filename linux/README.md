# Shutdown Timer для Linux

[English](#linux-installation) · [MIT](../LICENSE) · [@nikivle](https://github.com/nikivle)

Целевые системы — Debian 13, Ubuntu 24.04 LTS и CachyOS. Приложение для графического сеанса Linux использует Python 3.10+, PyQt6, systemd-logind и polkit. Запускайте таймер от своего имени.

<p>
  <img src="../images/linux.png" width="50%" alt="Таймер в Ubuntu">
  <img src="../images/linux-settings.png" width="45%" alt="Настройки Linux">
</p>

## Установка

Откройте терминал в каталоге с пакетом. В Debian и Ubuntu выполните

```sh
sudo apt install ./shutdown-timer_1.3.1_all.deb
```

В CachyOS выполните

```sh
sudo pacman -U ./shutdown-timer-1.3.1-1-any.pkg.tar.xz
```

Откройте «Таймер выключения» из меню приложений или выполните `shutdown-timer`. Если зависимости уже установлены, можно запустить отдельный файл командой `/usr/bin/python3 ./shutdown-timer`. При включённом графике оставьте его на месте.

В сеансе Wayland таймер предпочитает нативный интерфейс Qt. В Debian и Ubuntu для этого нужен пакет `qt6-wayland`. Если он отсутствует, Qt может использовать XWayland. Правила для Sway сохраняются в `$XDG_CONFIG_HOME/systemd/user` или `~/.config/systemd/user` и удаляются при отключении графика.

## Обновление и откат

Сохраните предыдущий пакет и его SHA-256. Перед заменой запишите график, отключите его, отмените активный таймер и закройте приложение. Сохраните копию файла настроек из каталога `shutdown-timer` в `$XDG_CONFIG_HOME` или `~/.config`. Для обновления выполните команду установки с новым пакетом.

Для отката установите сохранённый пакет той же командой, подставив его имя. Проверьте версию через `shutdown-timer --version`. При необходимости восстановите совместимые настройки из копии при закрытом приложении. Проверьте выбранное действие и заново включите график только после проверки времени и дней.

## Работа с таймером

1. Выберите действие в верхней части окна. Укажите интервал, точное время или дни недели.
2. При необходимости включите предупреждение и запрет сна. В настройках можно выбрать предупреждение за 30 секунд, 1, 5 или 10 минут и изменить четыре быстрых интервала.
3. Запустите таймер. Пока идёт отсчёт, закрытие окна сворачивает его в трей или на панель задач. Повторный запуск открывает это же окно.
4. В предупреждении или меню трея можно добавить 5, 15 или 30 минут. Для графика продление действует один раз.

**Сохраните документы перед выключением и перезагрузкой.** Таймер вызывает `systemctl -i`, чтобы приложения с запретом на завершение работы не останавливали выключение. Linux штатно завершает службы и размонтирует диски. Действие может отклонить система, например из-за прав пользователя или других активных сеансов. Таймер не запрашивает пароль и не меняет политики доступа.

### Если программа мешает выключению

На Debian 13 и CachyOS для игнорирования запретов приложений может понадобиться дополнительное право. Установленные пакеты содержат команду настройки. **Она даёт всем программам выбранного пользователя в активном локальном сеансе право игнорировать запреты выключения и перезагрузки.** Установка пакета сама по себе это право не выдаёт. Согласуйте изменение с администратором, если компьютер общий.

Для проверки до следующей перезагрузки выполните

```sh
sudo /usr/share/shutdown-timer/inhibitors temporary "$USER"
```

Для постоянного разрешения выполните

```sh
sudo /usr/share/shutdown-timer/inhibitors enable "$USER"
```

Чтобы отозвать разрешение, в том числе перед удалением программы, выполните

```sh
sudo /usr/share/shutdown-timer/inhibitors disable "$USER"
```

Постоянное правило хранится в `/etc/polkit-1/rules.d/80-shutdown-timer-ИМЯ.rules`. Оно остаётся после удаления пакета, пока вы его не удалите. Для временного правила используется `/run/polkit-1/rules.d`. Другие ограничения системы остаются в силе.

### График и возможности системы

- График запускается при входе через XDG Autostart. В Sway на системах с пользовательским systemd таймер отслеживает появление сокета Sway при входе. При обновлении с 1.3.0 отключите и заново включите график, чтобы включить эту поддержку. Для других минимальных оконных менеджеров без XDG Autostart добавьте `/usr/bin/shutdown-timer --weekly` в запуск графического сеанса. Разовый таймер работает до выхода из сеанса. Компьютер должен быть включён. График пропускает события, просроченные на 30 секунд и более.
- Для сна и гибернации нужна поддержка системы. Для блокировки требуется совместимый с logind блокировщик экрана. Запрет сна действует всё время, пока включён таймер или график.
- Интерфейс доступен на 13 языках. Для некоторых письменностей на минимальных образах могут понадобиться шрифты Noto. Проверка обновлений обращается к GitHub только по кнопке.
- Параметры записываются в `~/.config/shutdown-timer/settings.json`, автозапуск в `~/.config/autostart/shutdown-timer.desktop`. Учитывается `XDG_CONFIG_HOME`. Перед удалением отключите график и закройте таймер, затем выполните `sudo apt remove shutdown-timer` или `sudo pacman -R shutdown-timer`.

## Linux installation

For Debian 13, Ubuntu 24.04 LTS and CachyOS. In the download directory, install the appropriate package.

| Distribution | Command |
| --- | --- |
| Debian, Ubuntu | `sudo apt install ./shutdown-timer_1.3.1_all.deb` |
| CachyOS | `sudo pacman -U ./shutdown-timer-1.3.1-1-any.pkg.tar.xz` |

Run `shutdown-timer` from your desktop session, or open Shutdown Timer in the application menu. The standalone file runs with `/usr/bin/python3 ./shutdown-timer` if Python 3.10+, PyQt6, systemd-logind and polkit are available. Leave the file in place while a schedule is enabled.

**Save your work before shutdown or restart.** The timer uses `systemctl -i` to ignore shutdown inhibitors. System authorization still applies. Sleep, hibernation and screen locking depend on the OS and desktop session. The timer checks for updates only on request.

For native Wayland support on Debian and Ubuntu, install `qt6-wayland`. Qt can fall back to XWayland. Sway startup units are stored under `$XDG_CONFIG_HOME/systemd/user` or `~/.config/systemd/user` and removed when you disable the schedule.

### Updates and rollback

Keep the previous package and checksum. Note your schedule, disable it, cancel any running timer and close the app. Back up the settings under `$XDG_CONFIG_HOME/shutdown-timer` or `~/.config/shutdown-timer`. Run the install command with the new package. To roll back, run it with the previous local package instead. Check `shutdown-timer --version`, restore compatible preferences with the app closed if necessary and review the schedule before enabling it again.

### Optional authorization

Debian and CachyOS may require extra permission to ignore applications blocking shutdown or restart. Installing the package does not grant it. This permission covers **all programs running as the specified user in an active local session**. It does not authorize other administrative actions.

- Until reboot, use `sudo /usr/share/shutdown-timer/inhibitors temporary "$USER"`.
- To persist across reboots, use `sudo /usr/share/shutdown-timer/inhibitors enable "$USER"`.
- To revoke either permission, use `sudo /usr/share/shutdown-timer/inhibitors disable "$USER"`. Revoke it before uninstalling. A persistent rule under `/etc/polkit-1/rules.d/` survives package removal.

### Schedules

Choose the action, time and weekdays. Closing the window with a timer running minimizes it to the tray or taskbar. Reopen the app to restore it. Warning and sleep prevention can be toggled independently. Keep the computer awake and stay logged in. Weekly events late by 30 seconds or more are skipped. Timer settings and the sign-in entry use XDG configuration directories. On Sway with a systemd user manager, the timer watches for the Sway socket at sign-in. To enable this when upgrading from 1.3.0, turn the schedule off and back on. On other window managers without XDG Autostart, add `/usr/bin/shutdown-timer --weekly` to your graphical session startup. Disable the schedule and close the timer before uninstalling.

## Build and test / Сборка и тесты

From the repository root, run the following commands. Tests use mock power actions and isolated settings.

```sh
/usr/bin/python3 linux/build.py
QT_QPA_PLATFORM=offscreen /usr/bin/python3 linux/test_timer.py bin/linux/shutdown-timer
(cd bin/linux && sha256sum -c SHA256SUMS)
```

The build needs only Python 3.10+ with the standard library. Running the tests requires PyQt6 and time zone data. The files in `bin/linux` are unsigned.
