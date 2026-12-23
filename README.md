# P4 Lite

**Everyday Perforce operations inside the Unity Editor, fast and strict about locks.**

P4 Lite lets you check out, add, move, rename, delete, revert, submit and get latest without leaving Unity. It warns you before you edit a file someone else has locked, or one that's out of date. Perforce runs in the background, so the editor never waits on the server for more than a few seconds.

It is **not a replacement for P4V**. Use P4V for numbered changelists, shelving, resolving, history, branching and workspace setup. P4 Lite covers the things you do dozens of times a day, so you rarely need to leave Unity for them.

> **Status:** `0.x`, early. Tested on: Unity `6.2.10f1`, P4 Server `2025.1`, `<Windows / macOS / Linux>`. Please report problems with your setup (see [Reporting issues](#reporting-issues)).

---

## Contents

- [Why P4 Lite](#why-p4-lite)
- [Features](#features)
- [Requirements](#requirements)
- [Installation](#installation)
- [Setup](#setup)
- [Using it](#using-it)
- [How saving works](#how-saving-works)
- [Badges](#badges)
- [Local-only files](#local-only-files)
- [Always check the server](#always-check-the-server)
- [Settings](#settings)
- [Build machines and CI](#build-machines-and-ci)
- [Troubleshooting](#troubleshooting)
- [What P4 Lite doesn't do](#what-p4-lite-doesnt-do)
- [Contributing](#contributing)
- [License](#license)

---

## Why P4 Lite

Unity's built-in Perforce integration does a lot, but it talks to the server synchronously for most operations, so the editor can freeze on a slow connection. Working with no integration at all (an always-writable workspace plus *Reconcile Offline Work*) never freezes, but you lose the warnings that stop two people editing the same scene.

P4 Lite sits between the two:

- **Fast.** All Perforce work runs on a background queue. The few checks that must happen before Unity continues, such as checking out a file before it's saved, have a hard time limit of about 3 seconds per action.
- **Strict where it matters.** You can't check out or save a file someone else has exclusively locked, and there's no override. You're warned before editing a file that isn't the latest version.
- **Small.** About ten everyday operations, no dependencies beyond the `p4` command-line client, and everything else is left to P4V.

## Features

**Everyday operations**
- Check out, mark for add, revert and revert unchanged, from the Project window right-click menu or the Inspector header.
- Move, rename and delete in Unity are recorded in Perforce as moves and deletes, so file history follows renames. `.meta` files always go with their asset.
- New assets created in Unity are marked for add automatically.
- Get latest and force get latest, for selected files or the whole project.
- A check-in window: tick files, write a description, submit.

**Safety**
- **Locks:** files exclusively locked by someone else can't be checked out or saved. The lock is checked with the server before move and delete too.
- **Out-of-date files:** a warning before you check out or save a file someone has submitted a newer version of, with *Get Latest & Check Out* as the easy option.
- **Checked out by others:** a warning when someone else has the file checked out (non-exclusive). Saving can optionally be blocked for these files too.
- **Prefabs and Timelines:** prefab saves (Prefab Mode, Auto Save and Apply Overrides) and Timeline assets get the same handling. These file types can also be checked out as soon as you start editing, so you find out about locks before you've done the work.
- **"Not recorded in Perforce":** the check-in window lists local changes that aren't checked out or added, so nothing is silently left out of a submit.
- **Failed submits:** a clear message with the reason, plus *Retry*, *Open in P4V* or *Move back to default changelist*.
- **Files Get Latest skipped:** writable files that weren't updated are listed. Unchanged ones are updated automatically, and for changed ones you choose *keep mine* or *use the server version*.
- **Quitting and crashes:** Unity won't quit while Perforce operations are still running unless you choose to. After a crash, you're shown any changes that didn't reach Perforce.
- **Expired logins** are detected and reported once ("Please log in with P4V to update your ticket"). P4 Lite reconnects by itself when you switch back to Unity.

**Visibility**
- Coloured badges in the Project window for checked-out, added, moved, deleted, locked and local-only files.
- Status in the Inspector header ("Checked out", "Locked: jane", "Out of date").
- A Preferences page with connection status, background activity and a colour legend.

## Requirements

- **Unity 2021.3** or newer.
- **The Perforce command-line client (`p4`).** It's installed with P4V, or can be downloaded separately. It must be on your PATH, or you can set its full path in Preferences.
- **A Perforce server** that supports `p4 opened -x` and the `-k` options of `edit`, `move`, `delete` and `revert`. Recommended minimum: `2025.1`.
- **A typemap that locks Unity's unmergeable files.** Without it, lock warnings have nothing to warn about. See [Recommended typemap](#recommended-typemap).

## Installation

**From Git (recommended):** in Unity, open *Window → Package Manager → + → Add package from git URL…* and enter:

```
https://github.com/EquineDev/Unity_P4_Lite.git#<version>
In this example https://github.com/EquineDev/Unity_P4_Lite.git#v0.1.0
```

Replace the tag (`#v0.1.0`) with the version you want. Leave it off to always get the latest.

**From disk:** download or clone the repository, then use *Add package from disk…* and choose `Packages/<package-id>/package.json`.

**Embedded:** copy the `<package-id>` folder into your project's `Packages/` folder.

## Setup

1. **Turn off Unity's built-in Perforce mode.** Go to *Edit → Project Settings → Version Control* and set *Mode* to **Visible Meta Files**. Otherwise both integrations handle the same files.
2. **Log in once with P4V** (or `p4 login`). P4 Lite reuses your login ticket and never stores passwords.
3. **Connection details.** P4 Lite runs `p4` from your project folder, so a `P4CONFIG` file, `p4 set` values or environment variables are picked up automatically. You can also enter server, user and workspace under *Edit → Preferences → P4 Lite* and click *Apply & Test Connection*.
   > Use **exactly the same server address** in P4V and P4 Lite (for example `ssl:perforce:1666`, not `perforce:1666` in one and `ssl:` in the other). Login tickets are stored per address, so otherwise logging in through P4V won't log P4 Lite in.
4. **Check your typemap and `.p4ignore`** (below).


### Recommended `.p4ignore`

This assumes *Asset Serialization* is set to **Force Text** (the Unity default). Think carefully before locking `.asset` files: that also locks `ProjectSettings/`, which everyone touches.

Keep Unity's caches and generated files out of the depot:

```
Library/
Temp/
Obj/
Logs/
UserSettings/
MemoryCaptures/
Build/
Builds/
.vs/
.idea/
.vscode/
*.csproj
*.sln
*.suo
*.user
*.pidb
*.apk
*.aab
sysinfo.txt
crashlytics-build.properties
```

Set `P4IGNORE=.p4ignore` (for example `p4 set P4IGNORE=.p4ignore`) so the client uses it.

## Using it

**Project window → right-click → P4**

| Item | What it does |
|---|---|
| Check Out | Checks out the selection. Warns first if a file is out of date or checked out by someone else. Locked files are refused. |
| Mark for Add | Adds files that came from outside Unity. Files created in Unity are added automatically. |
| Get Latest | Syncs the selection to the latest revision. |
| Force Get Latest… | Overwrites your local copies with the server's version, after a confirmation. Checked-out files are skipped. |
| Revert… | Undoes your changes, after a confirmation. |
| Revert Unchanged | Reverts only files you didn't actually change. |
| Check In… | Opens the check-in window with the selection ticked. |

**Tools → P4 Lite:** *Check In…*, *Get Latest* (whole project), *Revert Unchanged Files*, *Refresh Status*, *Settings…*

**Check-in window**
- Rows can be selected (click, Ctrl/Cmd+click, Shift+click). The checkboxes decide what's submitted.
- Right-click any row for *Revert…*, *Revert Unchanged*, *Show in Project* and *Copy path*. These act on all selected rows.
- **Not recorded in Perforce:** local changes that aren't checked out or added. *Fix* adds them to the changelist.
- **Pending from failed submits:** changelists from submits that didn't go through, with *Retry*, *Open in P4V* and *Move back to default changelist*.
- Only the default changelist is shown. Use P4V for numbered changelists.

**Inspector header:** shows the selected asset's Perforce status, with a *Check Out* button when it can be checked out.

## How saving works

When Unity saves a file that isn't checked out:

| Situation | What happens |
|---|---|
| Not checked out, nobody else has it | Checked out automatically, then saved. |
| Exclusively locked by someone else | **Not saved.** Your changes stay in the editor. You're told who has it. There's no override. |
| Checked out (non-exclusive) by someone else | Saved with a warning, or blocked, depending on *Block saves if others have it checked out*. |
| Someone submitted a newer version | You choose: *Save anyway* (and resolve at check-in) or *Don't save* (the checkout is undone, and your changes stay in the editor). |
| Server slow to answer (over about 2.5 s) | Saved, and checked out in the background. Never for files the lock list shows as locked. With *Always check the server* on, the save is refused and you can try again. |
| File is in the local-only list | Made writable and saved, never checked out. |

## Badges

| Colour | Meaning |
|---|---|
| Blue | Checked out by you |
| Green | Marked for add |
| Orange | Moved or renamed (pending submit) |
| Red | Marked for delete |
| Purple | Exclusively locked by someone else |
| Grey | Other pending action (integrate, branch…) |
| Dark grey | Local-only file |

Hover over a badge for details. The legend is also on the Preferences page.

## Local-only files

Some files are rewritten by Unity all the time, but you don't want those changes submitted. Add them to a **Local-Only Files List**.

**Setting it up**
1. Open *Edit → Preferences → P4 Lite → Local-only files*.
2. Click **Create…** to make a new list asset, or assign an existing one in the **List** field. You can drag it in, or use the picker (the small circle button).
3. Click the field to find the list in the Project window, or **Edit** to open it in the Inspector.

You can also create one with *Assets → Create → P4 Lite → Local-Only Files List* and assign it afterwards.

**Adding files**
- **Assets and folders:** drag them into the list's *Assets* entries. These are stored by reference, so they keep working after a move or rename.
- **Path patterns:** for files that aren't assets or don't exist yet. `*` matches within a folder, `**` matches any depth. Examples: `ProjectSettings/*.asset`, `Assets/Generated/**`.
- **Note** (optional): why the entry is there, for your teammates.

The chosen list is stored in `ProjectSettings/P4LiteSettings.json`. Submit that file and the list asset, and the whole team uses the same list.

**What happens to listed files**
- Saved without being checked out (made writable locally if needed).
- Never marked for add automatically.
- Hidden from "Not recorded in Perforce" in the check-in window.
- Not offered in the "Get Latest skipped these files" dialog.
- Still recorded in Perforce when moved, renamed or deleted, so the depot doesn't drift from your disk.
- Shown with a dark grey badge.
- Explicit actions from the menu (*Check Out*, *Mark for Add*, *Force Get Latest*) still work, after a confirmation.

Tips:
- To make such files writable for everyone without any plugin, give them the Perforce `+w` file type, for example `p4 edit -t +w <file>` and submit.
- If nobody needs a file in the depot at all, use `.p4ignore` instead.

## Always check the server

By default, P4 Lite asks the server live before each check out, save, move and delete. It only falls back to recently cached information (refreshed in the background) if the server doesn't answer in time. That keeps Unity responsive on a slow connection.

Turn on **Always check the server (don't use cached answers)** in *Preferences → P4 Lite* if you'd rather an action be refused than decided from cached information.

| | Off (default) | On |
|---|---|---|
| Server answers in time | Live answer used | Live answer used |
| Server slow (over about 2.5 s) | Cached lock/status information used. A save goes ahead and the file is checked out in the background, unless the cache shows it's locked. | **Action refused:** "Couldn't confirm with the Perforce server in time." Nothing is saved without a checkout, and nothing is moved or deleted. Your changes stay in the editor; try again. |
| Menu items | Greyed out using cached information (for example *Check Out* on a locked file) | Always enabled; the live check decides |
| Badges and Inspector status | Cached, refreshed in the background | Still cached (they can't ask the server on every redraw), and labelled as possibly a little out of date |

Either way, Unity never waits more than about 3 seconds for Perforce.

**When to turn it on:** when being wrong costs more than being refused. For example, a large team where locks change constantly, or a server that's often slow. Working alone or on a fast local network, the default is fine.

## Settings

*Edit → Preferences → P4 Lite.* Settings are stored per user and per project, except the local-only list choice, which is a project setting (`ProjectSettings/P4LiteSettings.json`).

| Setting | Default | Notes |
|---|---|---|
| Enabled | On | |
| p4 executable, server, user, workspace | Blank | Blank means use `P4CONFIG`, `p4 set` or environment variables. |
| Check out on save | On | |
| Block saves if others have it checked out | Exclusive locks only | Exclusive locks always block. This setting also covers non-exclusive checkouts. |
| Mark new assets for add | On | |
| Record move / delete in Perforce | On | |
| Check out on first edit | `.playable`, `.prefab` | File types checked out as soon as you start editing. |
| Always check the server | Off | Never decide from cached information. On a slow server, actions are refused instead of guessed. See [Always check the server](#always-check-the-server). |
| Local-only files list | None | An object field: assign, drag in or *Create…* a list. Stored in `ProjectSettings/P4LiteSettings.json`. See [Local-only files](#local-only-files). |
| Refresh on focus, at most every | 30 s | |
| Background refresh interval | 120 s | |
| Project window badges | On | |
| Log every p4 command | Off | Turn this on when reporting issues. |

## Build machines and CI

P4 Lite does nothing when Unity runs in batch mode (`-batchmode`), so CI builds on an always-writable workspace aren't affected. If someone opens a build machine's project in the normal editor, turn P4 Lite off in Preferences on that machine.

## Troubleshooting

**"Please log in with P4V to update your ticket"**
Your login has expired. Log in with P4V, then switch back to Unity. If the message stays, P4V and P4 Lite are probably using different server addresses or users. Compare `p4 set` in a terminal from the project folder with P4V's connection, and with the details shown on the Preferences page.

**Lock warnings never appear**
Your server's typemap probably doesn't mark Unity files as exclusive (`+l`). See [Recommended typemap](#recommended-typemap).

**"Not recorded in Perforce" lists files**
Something changed locally without being recorded: edited outside Unity, saved while the server was slow, or a background operation failed. Click *Fix*, or reconcile in P4V.

**Get Latest didn't update some files**
They were writable (changed locally without a checkout). P4 Lite lists them and lets you keep yours or take the server's version.

**Anything else**
Turn on *Log every p4 command*, reproduce the problem, and include the Console output when you report it.

## What P4 Lite doesn't do

These are out of scope by design. Use P4V for:

- Numbered changelists and shelving
- Resolving and merging
- File history, diffs and revision graphs
- Branching, streams and integration
- Workspace and server setup, labels and jobs

It also doesn't detect changes made outside Unity until you open the check-in window.

## Reporting issues

Please include:
- Unity version and OS
- P4 Server version (`p4 info`) and `p4` client version (`p4 -V`)
- Whether your server runs in Unicode mode
- Console output with *Log every p4 command* turned on
- Steps to reproduce

## License

MIT, see [LICENSE.md](LICENSE.md).

Perforce, P4 and P4V are trademarks of Perforce Software, Inc. Unity is a trademark of Unity Technologies. This project is not affiliated with or endorsed by either. See [Third Party Notices.md](Third%20Party%20Notices.md).
