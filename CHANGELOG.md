# Changelog

What changed in the plugin, version by version. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow
[Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [2.3.0] - 2026-12-11

It needs Meerkat 2.10 or later.

### Added

- The model reads your notes to answer a question: "What did we decide about the release?". The
  names of your notes go along with a question; the model names the notes it needs or searches
  their text, and is sent at most five of them. Under the answer you read which, and behind *What
  was sent* what of them. *Read notes* in the settings switches it on; it is off until you do.
- What the plugin may do is switched one function at a time, on its page of the settings: *Send what
  the widgets report with a question*, *Write a briefing*, *Offer "Why did it fail?"*, *Read notes*
  and *Write notes*. What the plugin did before is on as before, so nothing changes until you
  switch something.
- What is sent of a failed pipeline is chosen part by part, under *Advanced* on the page of the
  settings: its stages, the jobs that failed, the end of their logs, and the errors further up in
  the logs. A part that is switched off is not fetched, and the model is told that it was kept back.

### Changed

- *Why did it fail?* and the briefing no longer stop at "I have no logs". Where a report does not
  show the cause, the model says what the report does show, what is missing and why, and how to get
  at it: the permission that is missing, the setting that keeps it back, or where to look.

- The page of the settings is drawn by Meerkat, like the pages of its own widgets. Who answers, with
  the key and the models, is the section above the switches.

## [2.2.0] - 2026-12-06

It needs Meerkat 2.3 or later.

### Added

- The model writes notes: ask it to write something down, or for an assessment worth keeping, and it
  adds a line to the scratchpad or creates a note of its own, in the folder `AI` unless the settings
  name another. Under the answer you read where the note went, or why it could not be written. Where
  the model is not sure, it asks first. With every provider, and without giving any of them a tool:
  the note is asked for in the text of the answer and written by the Notes widget.
- *The model may write notes* in the settings, which is on. Switched off, the model is not told about
  your notes.

### Removed

- *With reports* above the input: the reports go along by themselves.

### Changed

- *Why did it fail?* and the briefing no longer stop at "I have no logs". Where a report does not
  show the cause, the model says what the report does show, what is missing and why, and how to get
  at it: the permission that is missing, the setting that keeps it back, or where to look.

- What the widgets report goes along with a question by itself: with the first of a conversation, and
  with a later one once the reports changed. Until now it took *With reports* above the input, which
  the window of the hotkey did not have, so a question such as "Can we release?" was answered without
  anything to go by. What was sent can still be read under the question.
- The plugin needs Meerkat 2.3 or later: it is built against the contracts 2.2, which let a plugin
  write notes.

## [2.1.0] - 2026-12-06

The first version with a release to download. It runs in Meerkat 2.0 and later, on Windows and Linux.

### Added

- Claude Code as a third provider: answers come from the command line of Anthropic as it is installed
  and signed in on this computer, without an API key. It is only asked to answer: without tools,
  without what is set up for your projects, and without keeping the conversation among its sessions.
- What the plugin says about itself, `Meerkat.Plugins.AI.xml`, which Meerkat shows on the page
  *Plugins* of its settings.

### Changed

- *Why did it fail?* and the briefing no longer stop at "I have no logs". Where a report does not
  show the cause, the model says what the report does show, what is missing and why, and how to get
  at it: the permission that is missing, the setting that keeps it back, or where to look.

- The action on what a widget reports is called *Why did it fail?* instead of *Why?*, as it is now
  read in a menu and not on a button.
- What to do first is said with the cause, as text to read, and no longer among the lines of the log
  under a label *Next:*.
- The plugin is built against the package of the contracts on nuget.org; the source of Meerkat is no
  longer needed.

## [2.0.0]

Not released as a download. The first version: a chat with Claude or Ollama as a page in the panel and behind a hotkey, a
briefing from what the widgets share, *Why?* on a report, and *Summarize with AI* and *Ask AI about
this note* in the menu of a note.
