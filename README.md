# AI for Meerkat

[![CI](https://github.com/dominique-boerner/meerkat-ai/actions/workflows/ci.yml/badge.svg)](https://github.com/dominique-boerner/meerkat-ai/actions/workflows/ci.yml)

A language model for [Meerkat](https://github.com/dominique-boerner/meerkat), loaded as a plugin. It
answers questions without leaving the editor, and it reads what Meerkat already knows: what the
widgets report, and your notes, each only when you ask for it.

- **A hotkey to ask from anywhere.** `Ctrl+Alt+I` opens a single line above whatever you work in.
  The answer is written below it; `Ctrl+Enter` continues in the panel, `Esc` puts it away.
- **A page in the panel** with the conversation, which stays open next to your work.
- **A briefing** on what is wrong in your development environment, why, and what to do first,
  written from what the widgets share. On request, or by itself as soon as something breaks.
- **Questions about the state of things.** What the widgets report goes along with a question by
  itself: "Why is main red?", "Can we release?"
- **Why did it fail?** on what a widget reports, such as in the menu of a failed pipeline in the Git
  widget: the probable cause, the lines of the log that show it, and what to do next.
- **Answers from your notes.** Switched on in the settings, a question such as "What did we decide
  about the release?" is answered from what you wrote down: the model names the notes it needs, and
  under the answer you read which were read.
- **Notes it writes for you.** Ask it to write something down, or for an assessment worth keeping,
  and it writes the note itself: a line into your scratchpad, or a note of its own. Under the answer
  you read where it went. Where it is not sure, it asks first.
- **In the menu of a note:** *Summarize with AI* and *Ask AI about this note*. Both open the page
  with the note attached to the conversation.
- **Claude, Claude Code or Ollama.** Answers come from the Claude API, from Claude Code as it is
  installed and signed in on this computer, or from a model that [Ollama](https://ollama.com) runs
  here, in which case nothing that is asked leaves the computer.
- **In the action search** as *Ask AI*, *Write briefing* and *Start new chat*.

The widget has no entry in the status bar: a chat watches nothing, and the bar is for what does.

## What leaves a widget, and when

- The plugin reads what widgets report through the API Meerkat has for that, and nothing else of
  them. In Meerkat 2.0 and 2.1 a widget shares what it reports only after you switched on *Share with
  other widgets* on its page of the settings; later versions have no such switch, and what a widget
  reports is open to the plugins you installed.
- What the widgets report is read and sent with a question you ask, whatever it is about: the first
  of a conversation, and a later one once the reports changed. With Claude and Claude Code that goes
  to Anthropic; with Ollama on this computer it stays here.
- Without a question nothing is read or sent. The one exception is the briefing "when something
  breaks", which is off for Claude unless you switch it on.
- Whatever went along with a question or a briefing can be read below it, word for word, behind
  *What was sent*.
- A widget can name the parts its report is made of. Of a failed pipeline the Git widget names four:
  its stages, the jobs that failed, the end of their logs, and the errors further up in the logs.
  Each has a switch under *Advanced* on the page of the settings. A part that is switched off is
  neither fetched nor sent, and the model is told that it was kept back, so that it can say so.
- A note is read when you choose an entry on that very note, and sent with the question that
  follows. A note of more than 40,000 characters is cut off there, and the model is told so.
- With *Read notes* switched on, which it is not until you do so, the names of your notes go along
  with a question: title, folder and the day of the last change, of the 150 newest, without the
  archive. The model can then ask for notes by name or have their text searched, and is sent at most
  five, each up to 20,000 characters. Which notes were read stands under the answer, and their text
  behind *What was sent*. It gets no tool and no access to your files for it: it asks in its answer,
  and the plugin reads what the Notes widget lists. A briefing reads no notes.

## What it writes, and where

- With the Notes widget running, the model is told that it can write notes, and asks for one by
  ending its answer with a block that the plugin takes out and hands to the Notes widget. It gets no
  tool for it and no access to your files: the Notes widget writes, where it writes all notes.
- A note without a title becomes a line in the scratchpad. One with a title becomes a note of its
  own in the folder `AI` of your notes, which the settings can change. It never replaces a note: where
  the title is taken, the new one gets a number.
- Whatever was written is said under the answer, *Noted in AI/Release status.md*, and so is why a
  note could not be written. An answer that was stopped or broke off writes nothing.
- A note is written when you ask for one, or for an assessment to keep; that judgement is the
  model's, and a small model may get it wrong. *Write notes* in the settings switches it off: the
  model is then not told that it can write notes.

## Installing it

It needs [Meerkat](https://github.com/dominique-boerner/meerkat) 2.10 or later, on Windows or Linux.
Version 2.2 of the plugin runs in Meerkat 2.3 and later, the versions up to 2.1 in Meerkat 2.0 and later.

1. Download `Meerkat.Plugins.AI.zip` from the
   [latest release](https://github.com/dominique-boerner/meerkat-ai/releases/latest).
2. Exit Meerkat.
3. Unpack the zip into a folder named `Meerkat.Plugins.AI` in the plugins folder of Meerkat, so that
   `Meerkat.Plugins.AI.dll` lies directly in it:

   | | |
   |---|---|
   | Windows | `%LocalAppData%MeerkatpluginsMeerkat.Plugins.AI` |
   | Linux | `~/.local/share/Meerkat/plugins/Meerkat.Plugins.AI` |

   *Open plugins folder* on the page *Plugins* of the settings of Meerkat leads there.
4. Start Meerkat. The widget *AI* is in the panel and in the settings.

If it is not, the page *Plugins* of the settings lists the plugins that were found and says why one
does not work. To update, do the same with the newer zip; to remove the plugin, use *Remove* on that
page or delete the folder.

A plugin runs with all your rights, like any program you start. This one is open for you to read
before you install it, and [What leaves a widget, and when](#what-leaves-a-widget-and-when) says
what it does with what Meerkat knows.

## Setting it up

Open the settings of Meerkat and the page *AI*. Above is who answers; below, under *What it may
do*, each function of the plugin has a switch of its own.

**Claude.** Enter an API key from [platform.claude.com](https://platform.claude.com). It is stored in
the keyring of your system, not in the settings file, once Claude accepted it. Without a stored
key the environment variable `ANTHROPIC_API_KEY` is used. The model is `claude-opus-5-5` unless
another one of the account is chosen. Questions and answers are sent to Anthropic.

**Claude Code.** Needs no API key: Meerkat starts [Claude Code](https://claude.com/claude-code), the
command line of Anthropic, for every question, and what is asked counts towards the plan it is signed
in with. Install it, start `claude` in a terminal once and sign in; it has to be on the `PATH`. The
page says whether it was found. The model is the one Claude Code is set to unless `fable`, `opus`,
`sonnet` or `haiku` is chosen. Claude Code is only asked to answer: it gets no tools, none of what
you set up for your projects (CLAUDE.md, hooks, MCP servers, plugins), and the conversation is not
kept among its sessions. An `ANTHROPIC_API_KEY` of the environment is not handed to it, so that the
sign-in is used. Questions and answers are sent to Anthropic. Every question starts a process, so an
answer begins a moment later than over the API.

**Ollama.** Start Ollama and pull a model, for example `ollama pull llama3.2`. The page lists the
models found at the address, `http://localhost:11434` unless it was moved; choose one.

## What it does not do yet

- The conversation is kept in memory. It ends when Meerkat exits or a new chat is started.
- Answers are shown as plain text; Markdown is not rendered, and the models are asked not to use it.
- The model has no tools: it reads what it is sent and changes nothing, in Meerkat or anywhere else.
- Only widgets that report have something to share. Of the widgets Meerkat brings, that is Git so far.
- Text typed into the action search that matches no action is offered to the Notes widget, not to
  this one. Meerkat hands such text to the first widget that takes it.

## Building it yourself

With the .NET 10 SDK, on Windows or Linux. The contracts of Meerkat come from the package
[`DominiqueBoerner.Meerkat.Abstractions`](https://www.nuget.org/packages/DominiqueBoerner.Meerkat.Abstractions)
on nuget.org; no source of Meerkat is needed.

```
dotnet test
dotnet build src/Meerkat.Plugins.AI -c Release -t:InstallPlugin
```

The second line builds the plugin and copies it to where Meerkat looks for plugins when it starts:
`%LocalAppData%\Meerkat\plugins\Meerkat.Plugins.AI` on Windows, `~/.local/share/Meerkat/plugins/Meerkat.Plugins.AI`
on Linux. Exit Meerkat before: a loaded plugin keeps its files open. Start it afterwards, and the
widget is in the panel and the settings.

## How it is built

| | |
|---|---|
| `AIWidget.cs` | The widget: page, header, settings, hotkey and actions, and what it adds to Meerkat while it runs. |
| `Chat/` | `IChatProvider` and its three implementations. `ClaudeChatProvider` uses the official Anthropic SDK, `ClaudeCodeChatProvider` runs the command line of Claude Code and reads its stream, `OllamaChatProvider` uses the HTTP API of Ollama. `ChatPrompt` holds what the models are told. |
| `Findings/` | *Why did it fail?* on a report of a widget, and `ReportReader`, which leaves out the parts of a report the settings keep back. |
| `Notes/` | The entries in the menu of a note, `NoteTaker`, which finds the notes a model asks for in its answer and has them written, and `NoteLibrary`, which lists the notes and reads the ones a model asks to read. |
| `Settings/` | What is stored, the key in the keyring, the options Meerkat draws and the section the plugin draws above them. |
| `ViewModels/ChatViewModel.cs` | The briefing and the conversation, shared by the page and the window of the hotkey. |
| `Views/` | The page, its header, the settings and the window of the hotkey, in Avalonia. |
| `tests/` | The view models, the providers for Ollama and Claude Code against canned answers, and the views with the theme of Meerkat in a window no display shows. |

A further provider implements `IChatProvider` and is created in `AISettingsSource.Create`.

The plugin is built against the contracts of Meerkat, version 2.5, which Meerkat brings since 2.10:
they let Meerkat draw the settings of a plugin, a report name its sections, and a plugin list the notes. A Meerkat that brings an older minor version or another major version
refuses it.

A few tests ask the real Claude Code, and only when the environment variable `MEERKAT_AI_LIVE` is set:
it needs Claude Code installed and signed in. Everything else runs against canned answers and
reaches neither the network nor a model.

## Releasing

Raise `Version` in `src/Meerkat.Plugins.AI/Meerkat.Plugins.AI.csproj`, note what changed in
`CHANGELOG.md`, and push a tag named like the version, such as `v2.1.0`. The workflow *Release* runs
the tests, packs the zip and publishes it, and says what the entry in the
[registry of Meerkat](https://github.com/dominique-boerner/meerkat/tree/main/registry) has to name
for that version.

## License

[MIT](LICENSE)
