# Changelog

What changed in the plugin, version by version. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow
[Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added

- Claude Code as a third provider: answers come from the command line of Anthropic as it is installed
  and signed in on this computer, without an API key. It is only asked to answer: without tools,
  without what is set up for your projects, and without keeping the conversation among its sessions.
- What the plugin says about itself, `Meerkat.Plugins.AI.xml`, which Meerkat shows on the page
  *Plugins* of its settings.

### Changed

- The action on what a widget reports is called *Why did it fail?* instead of *Why?*, as it is now
  read in a menu and not on a button.
- What to do first is said with the cause, as text to read, and no longer among the lines of the log
  under a label *Next:*.
- The plugin is built against the package of the contracts on nuget.org; the source of Meerkat is no
  longer needed.

## [2.0.0]

The first version: a chat with Claude or Ollama as a page in the panel and behind a hotkey, a
briefing from what the widgets share, *Why?* on a report, and *Summarize with AI* and *Ask AI about
this note* in the menu of a note.
