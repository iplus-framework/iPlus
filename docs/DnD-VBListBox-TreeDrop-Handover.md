# Handover: Drag from BSOComponentSelector-TreeView onto VBListBox not dropping (Avalonia)

**Date:** 2026-11-06 (resolved same day)
**Workspace:** `/home/damir/SHARED/Devel/iPlusGit/V5/` (multi-root: `iPlus`, `iPlusMES`, `Avalonia`, `roslynpad`)
**Status:** ✅ **RESOLVED** — drop now works with the fixes below. This document is kept for future reference: the cursor-side XWayland work is still pending a KWin fix (KWin bug 496243 / KWin MR 10023), and once that ships in Wayland, re-testing the whole DnD pipeline against an updated Avalonia fork / upstream Avalonia will be needed (see section 7).

---

## 0. RESOLUTION (2026-11-06)

Three chain breaks were found in `gip.core.layoutengine.avui`, all deviations from the WPF original
(`gip.core.layoutengine/Controls/VBListBox/VBListBox.cs`):

### Fix 1 — VBListBox drop handlers were gated on `DragEnabled` (`VBListBox.cs`)
The avui port attached `AllowDrop` + `DragEnter/Over/Leave/Drop` handlers **only** when
`DragEnabled == DragMode.Enabled`, in `UpdateDragDropHandlers()` (called only from the
`DragEnabledProperty` change handler). The route selector XAML sets only the raw Avalonia
`DragDrop.AllowDrop="True"` (no `DragEnabled`), so **no drop handler was ever registered**.
WPF overrode `OnDrop` unconditionally.
**Fix:** `UpdateDragDropHandlers()` now attaches handlers unconditionally, guarded by
`_DragDropHandlersAttached`; it is called from `InitVBControl()` (after `_Initialized = true`,
before `LoadCyclicDataRefreshProperty()`) and detached in `DeInitVBControl()`.
`DragEnabled` now only gates drag *initiation* (`VBListBox_PointerPressed`), matching WPF.
Reference implementation that already worked: `VBDataGrid.OnInitialized` registers the same
handlers unconditionally (its `DragEnabled` gate is commented out there).

### Fix 2 — `VBTreeViewItem.ContentACObject` clobbered in legacy mode (`VBTreeViewItem.cs`)
With `VBShowColumns="ItemText"` the tree item's `Header` is a generated `VBTextBlock`, which is
`IACObject`. The `ContentACObject` getter re-synced `_ACObject` from `Header`, replacing the bound
`ACClassInfoWithItems` with the TextBlock control — so
`actionArgs.DropObject.ACContentList.OfType<ACClassInfoWithItems>()` in
`BSORouteSelector.ACActionToTarget` (`gip.bso.iplus/Routing/BSORouteSelector.cs` ~L429) returned
null even when the drop arrived.
**Fix:** the getter keeps the explicitly assigned `ContentACObject` when `Header is Control`
(legacy mode) and only re-syncs from `Header` for non-control `IACObject` headers.

### Fix 3 — over-strict drop-source check (`VBListBox.OnDrop`)
`e.Source is IACInteractiveObject` failed because `e.Source` is the ItemTemplate's `VBTextBlock`.
**Fix:** `OnDrop` walks up the visual ancestors (`GetSelfAndVisualAncestors().OfType<IACInteractiveObject>`)
and falls back to the ListBox itself (whose `VBContent` is the `ACActionToTarget` match — same
effect as the WPF routed-event behavior).

### Validation
Drag from the `BSOComponentSelectorRoute` tree onto `SelectedSourceComponent_0` and
`SelectedTargetComponent_0` works. Temporary `[VBList DnD]` / `[VBTree DnD]` traces were added
during diagnosis and **removed after user confirmation** (2026-11-06). All iPlus builds clean;
client `bin` DLLs refreshed.

### Key lesson for Avalonia ports of these controls
`DragDrop.AllowDrop="True"` in XAML does nothing by itself in the VB controls — **the control must
register the Avalonia `DragDrop.*` handlers itself**, and that registration must not depend on
`DragEnabled` (which governs drag-out, not drop-in). Check other ported controls for the same
wrong gate (grep `UpdateDragDropHandlers` / `AddHandler(DragDrop.` in `gip.core.layoutengine.avui`).


---

## 1. The problem

In `BSORouteSelector` (iPlus, Avalonia port `gip.core.layoutengine.avui`), the user should drag an item
from a **VBTreeView** (bound to `CurrentProjectItemCS`, hosted inside the *child BSO* `BSOComponentSelectorRoute`)
onto one of two **VBListBox**es bound to `SelectedSourceComponent` / `SelectedTargetComponent`
(hosted in the *parent BSO* `BSORouteSelector`). **The drop does nothing in Avalonia.**
The identical XAML works in the legacy WPF version.

### Relevant designs (Avalonia XAML, decrypted)

**BSORouteSelector design (route test tab):**
- Two list boxes are the drop targets:
  - `SelectedSourceComponent_0` → `VBContent="SelectedSourceComponent"`, `DragDrop.AllowDrop="True"`, `VBShowColumns="ACCaption"`, **no `VBSource`**
  - `SelectedTargetComponent_0` → `VBContent="SelectedTargetComponent"`, `VBSource="TargetComponentsList"`, `DragDrop.AllowDrop="True"`
- Both contain a custom `ListBox.ItemTemplate` with `vb:VBTextBlock` bindings (`{vb:VBBinding ValueT.ACUrlComponent}` etc.).

**BSOComponentSelector design (source of the drag):**
- `VBTreeView` with `VBContent="CurrentProjectItemCS"`, `VBSource="CurrentProjectItemRoot"`,
  `VBChilds="VisibleItemsT"`, `VBShowColumns="ItemText"` and **`DragEnabled="Enabled"`** — this is the drag source.

**Cross-BSO relationship:**
- `Mainlayout_0` hosts `VBDesign VBContent="*Mainlayout"` with `VBInstanceInfo`
  `BSOComponentSelectorRoute` (`SetAsDataContext=True`, `SetAsBSOACComponet=True`, `AutoStart=True`).
- The BSOComponentSelector writes the picked tree item back to the parent BSO via
  `ParentACComponent.ACUrlCommand("!SetACClassInfoWithItems", _CurrentProjectItemCS)`
  (see `BSOComponentSelector.CurrentProjectItemCS` setter, `BSOComponentSelector.cs` ~L211-227) —
  this is the *selection* path (works), **not** the drag-drop path.

- `BSORouteSelector.SetACClassInfoWithItems` (L~640) stores `CurrentComponent` (only used by the selector dialog callback).
- The **drop** is expected to arrive via `BSORouteSelector.ACActionToTarget` (L~370-390):
  ```csharp
  case nameof(SelectedSourceComponent):
      ACClassInfoWithItems aCClassInfo = actionArgs.DropObject.ACContentList
          .OfType<ACClassInfoWithItems>().FirstOrDefault();
      if (aCClassInfo != null && IsEnabledAddSource(aCClassInfo.ValueT))
          AddSource(aCClassInfo);
  ```
  → `IsEnabledAddSource(ACClass)` requires the dragged payload to be convertible to `ACClass`
  (`ACClassInfoWithItems.ValueT`). Note `IsEnabledRemoveSource` has a suspicious condition
  (`SelectedSourceComponent == null && !_SourceComponentsList.Any(...)` → returns early correctly,
  but review while you're there).

## 2. Where to investigate first (prioritized)

1. **`VBListBox` DragAndDrop region** (`gip.core.layoutengine.avui/Controls/VBListBox/VBListBox.cs`,
   region `#region DragAndDrop`, ~lines 1424-1511):
   - Static `DataFormat<string> VBListBoxDragFormat = DataFormat.CreateStringApplicationFormat("VBListBox")`.
   - Check what is registered on **drop** (`DragDrop.AddHandler` / `AllowDrop`), whether the handler
     fires at all (add `[VBList DnD]` Debug traces like we did before), and which format it expects vs.
     what the drag source puts into the `DataTransfer`.
2. **`VBTreeView` drag source** (`gip.core.layoutengine.avui/Controls/VBTreeView/VBTreeView.cs`):
   - `DragEnabled` handling: what payload/format is written into the Avalonia `DataTransfer`
     on `DragDrop.DoDragDrop`. **A format mismatch between VBTreeView (source) and VBListBox (target)
     is the most likely cause** — WPF used `DataObject` with `ACContentList` conventions; the Avalonia
     port must replicate this.
   - Note: last session we changed `VBTreeView.OnDragLeave` to call a no-op `HandleDragLeave`
     (DragLeave misfire fix). That is in branch `fix/x11-dnd-cursor` of the Avalonia fork? No —
     that file is in **iPlus**, uncommitted or committed in iPlus repo — verify with `git log`.
3. **`VBListBox` interaction methods** (region `#region Interaction Methods`, ~L1630-1674) and
   `ACAction`/`ACActionToTarget` plumbing of `VBControl` base classes (`gip.core.layoutengine.avui`,
   `VBControl.cs`, `IVBInteractiveObject`, `ACActionArgs`, `Global.ElementActionType`).
   - The WPF version handled drops through control-level `ACAction` → BSO `ACActionToTarget` with
     `VBContent` matching. Confirm the avui port actually calls `ACActionToTarget` on the BSO
     when a drop lands on the VBListBox (`VBContent` = `SelectedSourceComponent` must match the bound control).
4. **`DragMode` property differences:** the two list boxes are *not* symmetric —
   `SelectedSourceComponent_0` has no `VBSource`, `SelectedTargetComponent_0` has `VBSource="TargetComponentsList"`.
   In `VBListBox.InitVBControl`, `VBSource` drives `ACAccess`/query loading; the drop path may
   depend on `ACContentList` being populated. Test dropping on both targets separately to see if
   one works and the other doesn't (this asymmetry is a strong hint).
5. **`DragDrop.AllowDrop="True"`** is a raw Avalonia attached property on VBListBox. Verify the port's
   drop handling is not gated on the VB-level `DragMode` (which is `Enabled` only on the TreeView,
   **not set** on the list boxes) — possible that the avui VBListBox requires `DragEnabled != Disabled`
   (or a new `DragMode.DropEnabled` value) to attach drop handlers, and `AllowDrop` alone is ignored.

## 3. Knowledge carried over from the XWayland cursor session (read this first!)

The previous sessions debugged the *cursor* of the same drag-drop pipeline. Full details:
`../Avalonia/docs/DnDCursor-XWayland-Handover.md`. Key reusable facts:

### Framework mechanics (Avalonia.X11)
- `X11DragSource` (Avalonia fork, branch **`fix/x11-dnd-cursor`**, commit `9996e4441f`) now holds an
  **explicit XI2 grab** during drags; `X11Window.SetCursor` is suppressed via static
  `X11DragSource.IsDragCursorActive`. **Do not** reintroduce background grab/refresh threads — they
  steal events and oscillate effects (Copy↔None).
- DragLeave can fire spuriously (compositor quirks); the VBTreeView `OnDragLeave` → no-op fix from the
  earlier session exists for exactly that. A *stuck* handler/`IsDragCursorActive` after drop leads to
  frozen cursors and window-cursor leaks — the multi-window restore fix (`_cursorDefinedWindows`) is in the fork.
- Diagnostic pattern that worked before: `System.Diagnostics.Debug.WriteLine("[VBList DnD] ...")` style
  traces at every pipeline point (drag start, format serialization, Enter/Over/Leave/Drop on target side),
  run app from terminal, read traces, then **remove them again but only after asking the user.**
  (Getting burned: diagnostics were removed prematurely once.)

### Environment gotchas (important!)
- **Build order / stale DLL trap:** Avalonia-fork DLLs are referenced *directly from build output* by
  `iPlus/build/AvaloniaInclude.props` etc. After editing Avalonia.X11, a failing build can silently keep
  the old DLL in the client's `bin`. Always: build fork project → check `grep -cE " error "` (never rely
  on `tail` output) → build client → verify `ls -l .../bin/Debug/net10.0/Avalonia.X11.dll` timestamp.
  This session targets **`gip.mes.client.avui.Desktop` or `gip.iplus.client.avui.Desktop`** (whichever
  hosts the route selector screen) — same DLL-copy rules.
- `grep -c` returning exit code 1 on zero matches is not an error.
- When selecting XI2 events on a window, core events are *not* delivered (proved in probes).
- Multi-root workspace tasks: build tasks exist for Avalonia Desktop / Windows (wine) / Android.
- The user's machine: TUXEDO OS 24.04 (Ubuntu-based, **apt**, NOT pacman — tried and failed), KDE Plasma
  **Wayland**, apps run under XWayland. Xephyr (`:1` + `kwin_x11`) is the tool for real-X11 comparison.
  `QT_QPA_PLATFORM=xcb` forces Qt apps to XWayland.
- XWayland cursor freeze during drags is **KWin bug 496243**, fix in KWin MR 10023 — unrelated to
  app-side drop logic, do not confuse cursor symptoms with drop-functionality symptoms.

### Work habits (from user feedback in past sessions)
- **Never remove diagnostic logging without asking.** Only after the fix is confirmed.
- The user prefers: investigate thoroughly with temporary traces → fix → remove traces upon request.
- For Avalonia framework fixes the user later extracts them onto a branch based on *upstream master*
  for a PR; keep iPlus-specific changes separate.

## 4. First debugging recipe (suggested order)

1. Run `gip.iplus.client.avui.Desktop` (or MES client if the screen lives in MES) from terminal with a filter:
   `./gip.iplus.client.avui.Desktop 2>&1 | grep --line-buffered "DnD"`
2. Add traces to:
   - `VBTreeView` drag start (`DoDragDrop` call site, payload + format names)
   - `VBListBox` `DragEnter`/`DragOver`/`Drop` handlers (both `DragDrop.*` routed events and any VB-level ones)
   - `VBControl`/base `ACAction` dispatch → `BSORouteSelector.ACActionToTarget` entry (`VBContent`, `actionArgs.ElementAction`)
3. Reproduce the drag. Determine where the chain breaks:
   - No DragEnter on ListBox → `AllowDrop`/handler registration problem.
   - DragEnter but `DataTransfer` has no matching format → **format mismatch** between source/target.
   - Drop fires but `ACContentList` empty → serialization of `ACClassInfoWithItems` into the payload missing.
   - Drop fires, `ACActionToTarget` not reached → `VBContent` matching or event routing issue in VBControl base.
   - `ACActionToTarget` reached but `IsEnabledAddSource` false → payload type is not `ACClassInfoWithItems`
     or duplicates filter.
4. Compare with WPF: `gip.bso.iplus` WPF controls (e.g. `VBListBox` in `gip.core.layoutengine.wpf`) —
   the WPF drop convention (`DropObject.ACContentList`, `ElementActionType`) is the spec to replicate.
5. If format mismatch → unify: prefer using the existing `VBListBoxDragFormat` convention or a shared
   `VBDragDrop` helper class in `gip.core.layoutengine.avui/Helperclasses` (check if one exists; VBTreeView
   and VBListBox must agree).
6. Also verify **both** targets: dropping onto `SelectedTargetComponent_0` (with `VBSource`) vs
   `SelectedSourceComponent_0` (without) — asymmetries will pinpoint binding-panel involvement.

## 5. Suspects (short list)

| # | Suspect | Why |
|---|---|---|
| 1 | VBListBox drop handlers not attached in avui port | `DragDrop.AllowDrop` set in XAML, but VB-level registration may depend on `DragMode`/`VBContent`/`InitVBControl` |
| 2 | Drag payload format mismatch VBTreeView → VBListBox | `VBListBoxDragFormat` exists only in ListBox; TreeView may serialize `ACClassInfoWithItems`/`ACClass` differently |
| 3 | `ACContentList` not populated on drop payload | WPF's `ACContentList` convention must be rebuilt in `DataTransfer` |
| 4 | `ACActionToTarget` never called (routing/VBContent-match) | base control class plumbing between avui controls and BSO |
| 5 | Backwards-compat: `IsEnabledAddSource` false due to type mismatch (`ACClassInfoWithItems.ValueT`) | drop object content may be the wrapper, not `ACClassInfoWithItems` |

## 6. Files touched in the previous session (context, don't re-edit blindly)

- **Avalonia fork branch `fix/x11-dnd-cursor`** (commit `9996e4441f`, based on `master` = `origin/master`):
  `src/Avalonia.X11/{Selections/DragDrop/X11DragSource.cs, X11CursorFactory.cs, X11Window.cs,
  XI2Manager.cs, XLib.cs}` — XI2 explicit grab cursor fix + multi-window cursor restore + handover doc.
  Contains `[X11DnD]` Debug traces (remove only before upstreaming).
- **iPlus:** `gip.core.layoutengine.avui/Controls/VBTreeView/VBTreeView.cs` (`OnDragLeave` no-op fix),
  `gip.core.layoutengine.avui/Controls/VBTreeViewItem/VBTreeViewItem.cs` (XML `&` fix **and** the
  `ContentACObject` legacy-mode fix from section 0), `gip.core.layoutengine.avui/Controls/VBListBox/VBListBox.cs`
  (drop-handler fixes from section 0), `gip.bso.iplus/Routing/BSORouteSelector.cs` (this session's
  problem file — **no changes needed**; the BSO code was correct all along).

## 7. Re-test checklist for when Wayland/KWin ships the DnD cursor fix (KWin MR 10023)

The VBListBox drop fix above is **app-side and independent of the compositor**, but the cursor-side
work in the Avalonia fork (`fix/x11-dnd-cursor`, commit `9996e4441f`) was done against KWin's
XWayland cursor bug (496243). When the KWin fix reaches TUXEDO OS / Plasma, re-test with a
**plain upstream Avalonia** build (or a reduced fork) to see what can be dropped from the fork
before attempting an upstream PR:

- [ ] Drag cursor correct under stock KWin XWayland (no freeze, no Copy↔None oscillation) **without**
      the fork's `X11DragSource.IsDragCursorActive` suppression and XI2 explicit grab — if yes,
      those fork patches may be obsolete; strip them and re-test each candidate patch individually.
- [ ] DragLeave still fires spuriously? (The VBTreeView `OnDragLeave` → no-op workaround in iPlus
      must then be re-evaluated — if spurious leaves persist even on fixed KWin, the workaround
      stays; it is harmless otherwise.)
- [ ] Multi-window cursor restore (`_cursorDefinedWindows`) still needed?
- [ ] Whole route-selector scenario again end-to-end: drag tree item → both list boxes, plus
      cursor behavior during the drag.
- [ ] Then prepare the fork leftovers for upstream PR to Avalonia (keep iPlus-specific fixes
      separate — they are in the iPlus repo, not the fork).

Open questions that remain valid from the original investigation:
- Does the drop work when dragging **within** the same window/dock and across windows (multi-window)?
- Are there other VB controls in `gip.core.layoutengine.avui` with the same wrong `DragEnabled` gate
  on their drop handlers (see "Key lesson" in section 0)?
