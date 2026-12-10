# Notes for coding assistants

This project is a plugin for [Meerkat](https://github.com/dominique-boerner/meerkat), a desktop
overlay for developers on Windows and Linux. Meerkat loads the assembly from its plugins folder; every
public class in it that implements `IOverlayWidget` becomes a widget.

The contracts come from the package `DominiqueBoerner.Meerkat.Abstractions` (namespace
`Meerkat.Abstractions`). Read its types instead of guessing them, and
[Building widgets](https://github.com/dominique-boerner/meerkat/blob/main/docs/building-widgets.md)
for how they are meant to be used.

`Directory.Build.props` names the version of the package and of Avalonia. The views are Avalonia,
in the version Meerkat brings.

## Commands

- `dotnet build` builds the plugin and its tests, `dotnet test` runs the tests. Both from the root of the repository.
- `dotnet build src/Meerkat.Plugins.AI -c Release -t:InstallPlugin` also copies the plugin into the
  plugins folder of Meerkat: `%LocalAppData%\Meerkat\plugins` on Windows, `~/.local/share/Meerkat/plugins`
  on Linux. It fails while Meerkat runs, as a loaded plugin keeps its files open. Do not end Meerkat
  yourself; ask.

## What a widget consists of

- `Status` is its entry in the status bar, `Alerts` what needs attention, `View` its page in the
  panel. Raise `StatusChanged` whenever `Status`, `AdditionalStatuses`, `Alerts` or `StatusCard`
  changed.
- Optional: `HeaderView`, `Settings`, `StatusCard`, `Hotkeys`, and `Actions` for the action
  search. All have defaults, so only implement what the widget uses.
- The constructor may ask for `IOverlayState`, `IWidgetSettingsStore`, `IWidgetSecretStore` and
  `IOverlayCommands`. With the package `DominiqueBoerner.Meerkat.Ssh` also for `ISshClient` and
  `MachineRegistry`.

## Rules

- `StartAsync`, `StopAsync` and all code of a view run on the UI thread. Move I/O, processes and
  the network to background work, and cancel it in `StopAsync`.
- Keep reporting while the panel is closed. Only stop polling while `IOverlayState.IsVisible` is
  `false`.
- Do not catch what cannot be handled: if `View` or `StartAsync` throws, Meerkat suspends the
  widget, says so and offers a restart.
- Do not change the `Id` of the widget, of an action or of a hotkey: what the user stored is kept
  under it.
- Secrets such as tokens go into `IWidgetSecretStore`, never into the settings.
- `Error` is for what is broken and cannot wait, `Warning` for what can. No alert for a state the
  user chose or for a widget that is not set up yet; return a null `Status` then.
- Reach colors, fonts and styles of the theme with `DynamicResource` and keys such as
  `Overlay.Text`, `Overlay.TextMuted`, `Overlay.MonoFont`, `Overlay.Button` and `Overlay.Hint`. Do
  not set a background on the page.
- A named style of the theme is a `ControlTheme`: `Theme="{DynamicResource Overlay.IconButton}"`.
  Icons come from `Overlay.IconFont`, which only has the code points Meerkat itself uses.
- What the plugin adds to Meerkat through `IMeerkatApp` (actions on reports, entries in the menu of
  a note) is added in `StartAsync` and taken back in `StopAsync`.
- What the widgets report goes along with a question the user asks; nothing is read or sent without
  a question. A note is read once the user chose an entry on it, or, with *Read notes* switched on
  in the settings, once the model asked for it to answer a question; that switch is off until the
  user sets it. What was sent can be read on the page. Keep it that way for whatever is added.
- Each function of the plugin has a switch in `AIWidgetSettings`, which Meerkat draws. Add one
  for a new function, and leave what sends more than before switched off.
- Nothing is written into the notes unseen: what the model noted, and where, is said under the
  answer. The model gets no tools; it asks for a note in its answer, and the Notes widget writes it.
- Leave what Meerkat brings out of the folder of the plugin: the contracts and Avalonia.
- The plugin is built against one major version of the contracts; a Meerkat that brings another
  refuses it.
