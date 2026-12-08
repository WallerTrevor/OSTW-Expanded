# OSTW-Expanded UI button

Adds a **UI** button to the top right of VS Code's editor while an `.ostw`, `.del` or `.workshop` file is open. It
opens that file's game mode in the OSTW-Expanded editor, in a VS Code tab named **OSTW UI: <folder>**.

- **Which folder:** the nearest folder above the file that has a `ds.toml` (OSTW's project file). Without one, the
  folder that holds the file and everything it imports. Renames in the editor reach every file in that folder.
- **Which entry it compiles:** the `entry_point` in `ds.toml` if it names one, else the file that imports the one you
  clicked from (for a map's boss file, the map's `Main/index.ostw`).
- **Compiler:** the one in the OSTW extension's `ostw.deltintegerPath` setting. It must be an OSTW-Expanded build that
  includes the editor (`sh install-local.sh` in the fork makes one).
- **One tab per game mode.** Clicking UI from another file of the same mode shows that file in the tab that is
  already open. Closing the tab stops its compiler.

## Changes and saving

The tab edits VS Code's own copies of your files, so it and the text editors always show the same text:

- A change made in the tab shows as an unsaved file in VS Code, and a change typed in a text editor shows in the tab.
- **Save** in the tab, or Ctrl+S while the tab has focus, saves every file the tab changed. VS Code's Save works too.
- Ctrl+Z and Ctrl+Y in the tab undo and redo the tab's changes. A change that touched several files (a rename) is
  undone in all of them at once.
- When the tab changes a file that has no text editor open, VS Code opens a tab for it, because the file has unsaved
  changes. That tab closes again once the file is saved, or once it is back to its saved text.
- **Code** opens the file in a text editor beside the tab, with the open rule, enum, struct, class or method selected.

Output goes to the **OSTW UI** output channel.

## Install without Node

```sh
python3 package.py
code --install-extension ostw-expanded-ui-0.2.0.vsix
```

Then run **Developer: Reload Window** in VS Code.
