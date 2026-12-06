# Meerkat.Plugins.AI

A language model for [Meerkat](https://github.com/dominique-boerner/meerkat), loaded as a plugin. It
answers questions without leaving the editor, and it reads what Meerkat already knows: what the
widgets report, and your notes, each only when you ask for it.

- **A hotkey to ask from anywhere.** `Ctrl+Alt+I` opens a single line above whatever you work in.
  The answer is written below it; `Ctrl+Enter` continues in the panel, `Esc` puts it away.
- **A page in the panel** with the conversation, which stays open next to your work.
- **A briefing** on what is wrong in your development environment, why, and what to do first,
  written from what the widgets share. On request, or by itself as soon as something breaks.
- **Questions with the reports.** *With reports* above the input sends what the widgets share along
  with the next question: "Why is main red?"
- **Why?** next to what a widget reports, such as a failed pipeline in the Git widget: the probable
  cause, the lines of the log that show it, and what to do next.
- **In the menu of a note:** *Summarize with AI* and *Ask AI about this note*. Both open the page
  with the note attached to the conversation.
- **Claude or Ollama.** Answers come from the Claude API, or from a model that
  [Ollama](https://ollama.com) runs on this computer, in which case nothing that is asked leaves it.
- **In the action search** as *Ask AI*, *Write briefing* and *Start new chat*.

The widget has no entry in the status bar: a chat watches nothing, and the bar is for what does.

## What leaves a widget, and when

- A widget shares what it reports only after you switched on *Share with other widgets* on its page
  of the settings. Meerkat enforces that; the plugin never sees the rest.
- Nothing is read or sent until you ask: for a briefing, with *With reports*, with *Why?*, or with
  an entry in the menu of a note. The one exception is the briefing "when something breaks", which
  is off for Claude unless you switch it on.
- Whatever went along with a question or a briefing can be read below it, word for word, behind
  *What was sent*.
- A note is read when you choose an entry on that very note, and sent with the question that
  follows. A note of more than 40,000 characters is cut off there, and the model is told so.

## Setting it up

Open the settings of Meerkat and the page *AI*.

**Claude.** Enter an API key from [platform.claude.com](https://platform.claude.com). It is stored in
the keyring of your system, not in the settings file, once Claude accepted it. Without a stored
key the environment variable `ANTHROPIC_API_KEY` is used. The model is `claude-opus-5-5` unless
another one of the account is chosen. Questions and answers are sent to Anthropic.

**Ollama.** Start Ollama and pull a model, for example `ollama pull llama3.2`. The page lists the
models found at the address, `http://localhost:11434` unless it was moved; choose one.

## What it does not do yet

- The conversation is kept in memory. It ends when Meerkat exits or a new chat is started.
- Answers are shown as plain text; Markdown is not rendered, and the models are asked not to use it.
- The model has no tools: it reads what it is sent and changes nothing, in Meerkat or anywhere else.
- Only widgets that report have something to share. Of the widgets Meerkat brings, that is Git so far.
- Text typed into the action search that matches no action is offered to the Notes widget, not to
  this one. Meerkat hands such text to the first widget that takes it.

## Building and trying it

It needs Meerkat 2.0 or later, and is built with the .NET 10 SDK on Windows or Linux. Until the
contracts of Meerkat 2.0 are on nuget.org, it is built against the source of Meerkat: a checkout
named `meerkat` next to this repository, or the folder named in a `Local.props` next to
`Directory.Build.props`:

```xml
<Project>
  <PropertyGroup>
    <MeerkatSource>C:/src/meerkat</MeerkatSource>
  </PropertyGroup>
</Project>
```

```
dotnet test
dotnet build src/Meerkat.Plugins.AI -c Release -t:InstallPlugin
```

The second line builds the plugin and copies it to where Meerkat looks for plugins when it starts:
`%LocalAppData%\Meerkat\plugins\Meerkat.Plugins.AI` on Windows, `~/.local/share/Meerkat/plugins/Meerkat.Plugins.AI`
on Linux. Exit Meerkat before: a loaded plugin keeps its files open. Start it afterwards, and the
widget is in the panel and the settings.

If it is not, the *General* page of the settings lists the plugins that were found, and says why
one does not work.

## How it is built

| | |
|---|---|
| `AIWidget.cs` | The widget: page, header, settings, hotkey and actions, and what it adds to Meerkat while it runs. |
| `Chat/` | `IChatProvider` and its two implementations. `ClaudeChatProvider` uses the official Anthropic SDK, `OllamaChatProvider` the HTTP API of Ollama. `ChatPrompt` holds what the models are told. |
| `Findings/` | *Why?* on a report of a widget. |
| `Notes/` | The entries in the menu of a note. |
| `Settings/` | What is stored, the key in the keyring, and the page of the settings. |
| `ViewModels/ChatViewModel.cs` | The briefing and the conversation, shared by the page and the window of the hotkey. |
| `Views/` | The page, its header, the settings and the window of the hotkey, in Avalonia. |
| `tests/` | The view models, the Ollama provider against canned answers, and the views with the theme of Meerkat in a window no display shows. |

A further provider implements `IChatProvider` and is created in `AISettingsSource.Create`.

The plugin is built against the contracts of Meerkat, version 2.0. A Meerkat that brings another
major version refuses it.
