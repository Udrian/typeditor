# typeditor

## UI ownership

TypeDitor builds with TypeD as its only project reference. It owns the generic
component browser/explorer, Properties, Command History, Output, camera toolbar,
component/icon/content pickers, rename/move-target dialogs, and primitive
property templates. These use TypeD contracts rather than engine types.

TypeDCore owns entity/scene/drawable creation, custom-property and content-reference
dialogs, the engine Viewer and Content panels, and their view models. Color,
Vec2, and engine-content templates are resources of TypeDCore, not TypeDitor.
Module initialization attaches the engine panels; unloading removes them.
Existing panel IDs are preserved.

Choose **Create Component** from the Project menu or a component context menu
to select an Entity, Scene, or Drawable root in one dialog. Parent choices are
restricted to the selected root. The component browser also suggests the
selected namespace.
The base-type field autocompletes fully qualified types for the selected root;
after selection it shows the name with the namespace underneath.
Add, edit, or remove custom properties in the creation dialog; inherited
custom properties are listed read-only. Draft properties are not remembered
for the next component, and cancelling leaves the project unchanged.
For Entity components, **Update this entity** and **Draw this entity** control
the generated update and draw methods and are enabled by default; inherited
capabilities cannot be disabled.
Right-click a component in the browser and choose **Create Derived Component**
to use it as the new component's base type.
Choose **Edit Component** (or press F2 in the component browser) to edit the
same fields on an existing component. Save the project first. The edit changes
only that component's definition; it does not change user C#, dependent
components, or generated code. Fix affected references and remove any obsolete
generated files manually, then reopen the project to regenerate code.
Component edits support undo and redo when the project has no pending saves.
Hover a component in the browser to see its base and root types and its custom
properties, including inherited public and protected properties.
Both **Create Component** and **Add Property** have **Remember fields** enabled
by default to reuse the last successfully submitted values for that project. Names are
always left blank; cancelling a dialog does not change the saved values.

TypeDitor's generic dialog service raises TypeD's `CreateComponentDialogHook`
and `AddCustomPropertyDialogHook`. A loaded core module supplies those dialogs
and their asynchronous results. Without a provider, the request returns no
result. Neither project requires a reference to the other.

Build the standalone editor solution with `dotnet build TypeDitor.slnx`.

## Release notes

Each TypeO repository can include a `release-notes.json` at its root. Before
tagging a release, add its exact version at the beginning of `releases` and
keep older entries so projects that skip releases can see the intervening
changes. All three categories are optional:

```json
{
  "releases": [
    {
      "version": "1.2.0",
      "features": ["Describe a feature."],
      "fixes": ["Describe a fix."],
      "breakingChanges": ["Describe a compatibility change."]
    }
  ]
}
```

TypeDitor's and TypeD's files are copied into the installed application; module files are
read from the installed module version or local override. No network request
is needed. Opening a project shows the current notes and any releases since
the versions previously acknowledged for that user and project. **Close**
leaves them unacknowledged; **Hide until next update** acknowledges available
notes. Missing, invalid, or incomplete notes remain unacknowledged and are
reported again. Local development modules do not trigger the popup.

Use **Help > About > Release notes** to read the full history for TypeDitor or
TypeD, or an installed module, including a local module. Existing releases without a
notes file are reported as unavailable; the initial files are empty until
release authors add entries.

## Autosave

Autosaves and save activity are stored under the local application data
`TypeO\Autosaves` and `TypeO\SaveState` folders.

## Panels

Drag component definitions from the Component Browser onto a Component Explorer
row to add children through the normal add-child command. The row highlights only
when its child filters and limits allow the definition. Existing explorer-node
drags continue to move or reorder nodes; definition drops always add children.

Use a panel's Auto Hide control to move it to an edge tab. Click the tab to
show the panel temporarily, or pin it again to keep it visible. Auto-hidden
panels remain checked in **View > Panels**; uncheck one to close it.
Panels can also be floated in separate windows and are restored with the dock
layout.

The **Layouting** toolbar lets you create a named layout from the current
arrangement, save changes to it, reset it, or delete it. Selecting a layout
restores its saved panel and toolbar arrangement, including toolbar visibility.
Older saved layouts retain the current toolbar arrangement until saved again.
**Original** restores the default layout and
cannot be overwritten or deleted. The current session arrangement is saved
separately and restored when reopening the editor.
The command palette also provides **Save layout** for the selected writable
layout and **Load layout** to choose any saved layout. Press **Enter** in the
layout list to load the selected layout.

Run the auto-hide regression tests with
`dotnet test TypeDitorTest\TypeDitorTest.csproj --filter FullyQualifiedName~DockAutoHideTests`.

## Toolbar layout

Drag a toolbar group's grip to reorder it or move it to another row. Drop it on
the upper or lower half of a panel to attach it to that panel's top or bottom.
The group follows its panel, including into floating windows, and is shown only
when that panel is active. Drop it on the main toolbar to return it, or use
**View > Toolbar** to choose a destination or change visibility. Drop above or
below a toolbar to create a row. Groups wrap when there is not enough room.
Positions and visibility are saved per project and user and in layout presets.
By default, the Graph toolbar group is attached to the bottom of the Graph panel.
Existing saved toolbar locations are preserved; select **Original** to restore
the default arrangement.

## Custom properties

Right-click a custom property on its declaring component in the Properties
panel to edit or remove it. The confirmation groups property values by
component, with named node paths, current values, and replacement values. The
declaring component itself is not listed.
Inherited nested components are shown only when their property is overridden
in that component.
Type changes let you edit converted values. Values that cannot be converted
use the new default. Changing access away from public removes displayed values
and overrides after confirmation. Non-public properties do not appear in the
Properties panel.

Editing a property updates its component data and generated TypeO code only.
User-authored C# project files are not changed; fix references affected by a
rename, type change, or access change manually. Removing a property lists
possible source references for manual repair. Edit and removal support undo
and redo.

## Local automation

Set `TYPEDITOR_AUTOMATION_TOKEN` to a secret random value of at least 32 UTF-8
bytes, then launch `TypeDitor.exe --automation-port 3210` (optionally with
`--project`). The server is opt-in and listens only on IPv4 localhost. Anyone
with the token can operate the editor, so keep it private. The environment
variable is removed from the editor process before child processes are started.

Open a TCP connection for each request and send one UTF-8 JSON object followed
by a newline. Every request needs `token` and `command`; the server responds
with one newline-terminated object containing `ok` and either `result` or
`error`, then closes the connection. Requests are limited to 65536 bytes.
For example:

```json
{"token":"YOUR_SECRET_TOKEN","command":"screenshot"}
{"token":"YOUR_SECRET_TOKEN","command":"mouse.click","x":100,"y":50,"button":"left"}
{"token":"YOUR_SECRET_TOKEN","command":"key.press","key":"S","modifiers":["ctrl"]}
{"token":"YOUR_SECRET_TOKEN","command":"text.input","text":"Hello"}
{"token":"YOUR_SECRET_TOKEN","command":"command.execute","id":"edit.undo","payload":{}}
{"token":"YOUR_SECRET_TOKEN","command":"command.execute","id":"viewer.set-camera","payload":{"x":100,"y":50,"zoom":2}}
```

Actions target the active editor window, including a dialog when it is active.
When the editor is in the background, they target its most recently opened
visible, enabled window instead; OS focus is not required.
Visible modal dialogs take priority over their owner, even if the OS still
reports the owner as active.
Mouse clicks wait for rendered press and release frames before replying, allowing
consecutive clicks to be observed separately by the embedded game.
The screenshot result contains base64 PNG `image`, pixel `width` and `height`,
display `scale`, and `warnings`. Coordinates are logical client-area pixels;
divide screenshot pixel coordinates by `scale` before clicking. Buttons are
`left` (default), `right`, or `middle`; modifiers are `ctrl`, `shift`, `alt`,
and `meta`. Keys use Avalonia `Key` names; use `text.input` to enter text.
Input is delivered through Avalonia rather than the operating system, so it
does not control other applications or native window decorations. Screenshots
use Avalonia visual rendering and include supported viewer OpenGL frames.
Unsupported OpenGL controls or failed captures return an error rather than an
incomplete image. Native decorations and separate popup surfaces are not captured.

### Executing editor commands

`command.execute` takes a registered editor command `id` and a required JSON
object `payload`. It runs on the UI thread through the editor command registry
and responds after synchronous execution with
`{"ok":true,"result":{"id":"edit.undo","executed":true}}`.
Unknown commands, unsupported commands, invalid payloads, and commands whose
execution conditions are not met return `ok:false` with an `error`. Commands
require the target to be the main editor window, not a dialog or floating window.

Initially supported commands:

- `edit.undo` and `edit.redo`: empty payload `{}`, using the existing history.
- `viewer.set-camera`: required finite numbers `x`, `y` (world coordinates at
  the top-left) and `zoom` (0.05 to 32). Requires an active viewer camera.

Payload field names are case-sensitive; unexpected or duplicate fields are
rejected. Other existing commands are not exposed automatically.

To expose a synchronous command from a module, register it with
`IEditorCommandRegistry.RegisterJson`, providing its normal execute delegate,
a JSON validator/parser returning its typed parameter, and its normal
`canExecute` predicate. UI, shortcut, and JSON invocation share the execute
delegate. Invalid payloads must throw before modifying editor state.
`EditorCommand.SupportsJson` identifies opted-in commands. Dispose the returned
registration on unload, as for other commands. Dialog-based and `async void`
commands need an awaited execution contract before they can be exposed.

## Project window

Launch `TypeDitor.exe --project "C:\path\to\project.typeo"` to open a project
directly. Relative paths are resolved from the launching working directory.
If the project cannot be opened, the project window remains available.

Launch `TypeDitor.exe --new-project "C:\path\to\MyGame"` to create and open a
project in a new or empty directory. With no module options, the latest release
of TypeOCore is installed. To choose modules, repeat `--module`, for example
`--module Udrian@TypeOCore --module Udrian@TypeOTK-1.2.3`. Omitting a version
selects the latest release; dependencies may raise selected versions as in the
project dialog. `--project` and `--new-project` cannot be combined. If creation
fails, the project window opens and partially created files may remain.

The Project Window scans configured folders recursively for TypeO executable
projects and lists those with a matching `.typeo` project file. Configure the
**Project scan folders** list in Options with the folder picker; recently opened
projects appear first. The default scan folder is `Documents\TypeD`. The same
window is available at startup and from **File > Open Project**.
Each project shows the TypeD project format version stored in its `.typeo`
file. **Upgrade on open** means the file uses an older format and will be
upgraded (with a backup) when opened; **Needs newer TypeD** means the file is
from a newer editor. Module format upgrades are checked when the project opens.
When creating a project, pick its **Project Folder** from the configured scan
folders, or use **...** to choose another folder. That folder is added to the
scan folders once the project has been created.
Right-click a project for **Open**, **Rename**, **Delete**, and **Update
Modules**. Rename shows the project-related files and settings it found so you
can choose which associated paths to change. Delete confirms before removing
the project folder, its per-user settings/theme data, and its recent entry.
Update Modules opens the Modules dialog directly without opening or building
the project. Install, update, remove, and local-module actions save dependency
configuration immediately; modules are resolved, built, and loaded the next
time the project is opened. An already open project keeps using live module
management.

## Copying nodes

With the Component Explorer or Viewer focused:

- **Ctrl+D** duplicates the selected node as a sibling immediately after it.
- **Ctrl+C** copies the node, its properties, and its complete child hierarchy
  to the system clipboard as a snapshot.
- **Ctrl+V** pastes a new instance under the selected node in Component Explorer.
  In the Viewer it pastes under the hovered node, or the opened component root
  when the pointer is over empty space. In the Viewer,
  a writable `Vec2 Position` is placed at the current mouse world position,
  relative to the parent. Other nodes retain their copied position.

Duplicate and Paste support undo/redo. Each inserted root gets a fresh ID;
inherited child identities and nested property overrides are preserved.
Text fields retain their normal editing shortcuts. These command shortcuts can
be customized in Options.
Copy, Paste, and Duplicate are also available in the Command Palette when their
target is valid. The palette captures the selection and viewer paste location
before its search field takes focus.

Right-click a node in the Viewer for Duplicate, Copy, and Paste. Right-click
empty viewer space for Paste; the menu also offers Open Component and, when a
component is open, Close. Paste is disabled when the system clipboard contains
no compatible node. Clipboard snapshots require the same component/module format
versions and available component types in the destination project; copy again
after a format upgrade.

Selection, clipboard, and viewer-camera services now come from TypeD, not
TypeDCore. Clipboard command data uses TypeD's engine-independent world
coordinates; the core module still handles positioning engine nodes.

Run node clipboard snapshot checks with
`dotnet test ../typed/TypeDTest/TypeDTest.csproj --filter FullyQualifiedName~NodeClipboardModel`.
Run engine paste-position checks with
`dotnet test ../typeocore/TypeOCoreTest/TypeOCoreTest.csproj --filter FullyQualifiedName~ClipboardPosition`.

## Options

Settings use the same registered property editors as the Properties panel.
An explicitly associated `PropertyTemplateType` is used first; otherwise the
editor is selected by the setting or property's value type (even for null
values). This allows a registered editor to be reused for different value
types without changing the default editor for every value of those types.
Edits pass typed values to the setting's save callback. Revert restores the
inherited default value and refreshes the editor.

Use the filter at the top to search setting names, descriptions, categories,
command IDs, or shortcut bindings. Category selection narrows the search.

Right-click a setting or shortcut and choose **Set as project default** to save
only that setting (or individual command binding) in the project's
`TypeO/Settings/<Context>.json`. This is saved immediately and can be shared with
the project. User settings still take precedence. **Revert** clears the user's
override and restores the project default, falling back to the system or
built-in default when no project default exists.

Settings with a project default show a **Project default** label and a
**Remove project default** context-menu action. Removing one preserves user
overrides and other project settings; an inherited value updates immediately.
Project-default actions require an open project. Existing setting files remain
readable; newly edited scopes track explicit setting names so even a value
equal to the built-in default can override a project value.

**Viewer > Viewer Clear Color** changes the editor scene's background immediately
and is saved in the Viewer settings context. Revert restores the original purple
background. Game scene backgrounds are not changed.

Shortcuts keep their key-combination capture field, conflict checks, and
Backspace/Delete clearing behavior.

Run the options editor regression tests with
`dotnet test TypeDitorTest\TypeDitorTest.csproj --filter FullyQualifiedName~SettingEditorTests`.

## Theme settings

The Theme dialog saves the mode and color scheme using `ThemeSettingContext`.
Choices are applied in increasing priority:

- **System**: the editor default, stored in the common application-data
  `TypeO/Settings/Theme.json` file.
- **Project**: the shared override in the project's `TypeO/Settings/Theme.json`.
- **User**: the current user's override for that project, stored in local
  application data under `TypeO/Settings/<ProjectName>/Theme.json`.

Select **Use inherited theme** in the Project or User scope to remove that
override. Removing a User override restores the Project theme, or System if
the project has no override. Higher-priority overrides still apply when editing
a lower-priority scope. Cancel discards unsaved theme choices.

Legacy flat theme files remain readable. The former editor-default file in local
application data is used until a System theme is saved. Saving writes the
setting-context format. System changes may require write permission to the
common application-data directory; save errors are displayed in the dialog.
Custom color-scheme files are unchanged.