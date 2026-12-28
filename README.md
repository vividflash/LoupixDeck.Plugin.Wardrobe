# LoupixDeck Wardrobe plugin

A [LoupixDeck](https://github.com/RadiatorTwo/LoupixDeck) plugin that controls Wardrobe (VTube Studio outfits) from a Loupedeck device. Keys show Wardrobe's item icons and light up while an item, preset or expression is on.

Requirements: Wardrobe with API access turned on (Settings > Advanced > API access). The plugin finds Wardrobe and its key by itself and reconnects when Wardrobe restarts.

## Commands

Pick items, presets, models and expressions from the live lists in the command menu (Wardrobe > ...).

| Command | What it does |
|---|---|
| `Wardrobe.Status` | Connection state; press shows the Wardrobe window |
| `Wardrobe.ItemToggle(<item>)` | Put an item on or take it off |
| `Wardrobe.ItemOn(<item>)`, `Wardrobe.ItemOff(<item>)` | Put on / take off |
| `Wardrobe.CategoryRemoveAll(<category>)` | Take off everything in a category |
| `Wardrobe.RemoveAll` | Take off everything |
| `Wardrobe.Random` | Random outfit |
| `Wardrobe.Undo` | Undo the last change |
| `Wardrobe.Lock`, `Wardrobe.LockIn`, `Wardrobe.Unlock` | Lock items |
| `Wardrobe.PresetApply(<preset>)` | Apply a preset; green when all of it is worn, amber when some |
| `Wardrobe.PresetSlot(<n>)` | Apply the preset at position n (Outfit 1 to 9 in the menu), so a key keeps working when a preset is replaced |
| `Wardrobe.ModelLoad(<model>)` | Load a model |
| `Wardrobe.ExpressionToggle(<owner>,<file>)`, `Wardrobe.ExpressionOn(<file>)`, `Wardrobe.ExpressionOff(<file>)` | Expressions of the head or of an item |
| `Wardrobe.ExpressionsOff` | Turn off all head expressions |
| `Wardrobe.VtsConnect` | Connect to VTube Studio |
| `Wardrobe.AppShow` | Show the Wardrobe window |

## Settings

Shows the connection state. Port and key are only needed when Wardrobe runs on a port the plugin cannot find.
