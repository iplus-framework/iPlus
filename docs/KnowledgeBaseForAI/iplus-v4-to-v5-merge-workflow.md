# V4 → V5 Merge Workflow (iPlus and iPlusMES)

*(Knowledge base for AI-assisted merges. Read this before merging V4 changes into V5.)*

## Scope

V5 is developed independently, while legacy V4 changes are still merged regularly into V5.
The repositories are:

| Repository | V5 target | V4 source | V5 target framework |
|---|---|---|---|
| `iPlus` | `originV5/main` (`main`) | `originV4/master` | .NET 10 + EF Core |
| `iPlusMES` | `originV5/main` (`main`) | `originV4/master` | .NET 10 + EF Core |

Merge order is mandatory:

1. **`iPlus` first**
2. **`iPlusMES` second**

`iPlusMES` references the V5 `iPlus` projects, so core API/build changes must be merged first.

Do not push unless the user explicitly asks.

---

## 1. User prerequisites: database and EF Core model generation

The user prepares the database and generated EF Core models **before** the merge starts.

1. The latest V4 SQL scripts are copied into the application output directory and the
   application is started so the SQL Server database is updated.
2. The EF Core model update scripts are run so newly added database columns exist in the
   generated V5 EF model.
3. Only then are the V4 changes merged and the data models compiled.

This order is important: **do not merge first and wait for the compiler to discover missing
database columns**. If an EF model is regenerated after the merge, generated files may need
extra conflict resolution.

### Model update scripts

Run them from their `CodeTemplates` directory (the scripts use paths relative to the current
working directory):

```bash
cd /home/damir/SHARED/Devel/iPlusGit/V5/iPlus/gip.core.datamodel/CodeTemplates
./iPlusModelUpdate.sh

cd /home/damir/SHARED/Devel/iPlusGit/V5/iPlusMES/gip.mes.datamodel/CodeTemplates
./iPlusModelUpdate.sh
```

What they do:

* Scaffold `EFModels/` from the configured SQL Server database.
* Generate compiled models under `EFCompiledModels/`.
* Temporarily toggle `EnableEFDesignTime` in `build/EntityFramework.Build.props` and restore it
  on exit.
* Leave the normal `UseModel(...)` startup enabled and the connection string commented in the
  generated context.

Generated locations:

* `iPlus`: `gip.core.datamodel/EFModels/iPlusV5Context.cs`, `EFCompiledModels/iPlusV5ContextModel.cs`
* `iPlusMES`: `gip.mes.datamodel/EFModels/iPlusMESV5Context.cs`, `EFCompiledModels/iPlusMESV5ContextModel.cs`

The scripts contain hardcoded development connection strings (`iPlusV5` / `iPlusMESV5` on
`gipDLVmSQL1.incus`). Treat them as local tooling; do not edit them as part of a merge.

### Before proceeding as the AI

Check for local changes caused by model regeneration:

```bash
git status --short
```

Typical regenerated files:

* `gip.*.datamodel/EFModels/*`
* `gip.*.datamodel/EFCompiledModels/*`
* `gip.mes.datamodel/EFModels/iPlusMESV5Context.cs`
* `gip.mes.datamodel/EFCompiledModels/iPlusMESV5ContextModelBuilder.cs`

Never discard or revert these files. They are required for the merged V4 partial entity
classes to compile.

If the generated EF model is missing a column added by a new V4 SQL script, stop and ask the
user to apply the script and rerun `iPlusModelUpdate.sh`. Prefer regeneration over hand-editing
generated files. If a manual workaround is unavoidable, update all three places consistently:

1. `EFModels/<Entity>.cs` (entity property)
2. `EFCompiledModels/<Entity>EntityType.cs` (property + `propertyCount`)
3. `EFModels/<Context>.cs` (`entity.Property(e => e.PropertyName)` mapping)

---

## 2. Per-repository merge procedure

Run this sequence for `iPlus`, verify it, then repeat for `iPlusMES`.

### 2.1 Inspect state

```bash
cd /home/damir/SHARED/Devel/iPlusGit/V5/iPlus   # or .../iPlusMES
git status --short --branch
git remote -v
git branch --no-color -vv
```

Expected remotes:

* `originV4` → `ssh://.../V4/iPlus.git` or `.../V4/iPlusMES.git` (fetch only)
* `originV5` → GitHub `iplus-framework/iPlus` or `iplus-framework/iPlusMES`

### 2.2 Fetch both remotes

```bash
git fetch --prune originV4 master
git fetch --prune originV5 main
```

Check whether V4 actually has changes to merge:

```bash
git rev-list --left-right --count HEAD...originV4/master
git merge-base --is-ancestor originV4/master HEAD
echo $?    # 0 = V4 tip is already contained in V5 HEAD
```

If `originV4/master` is already an ancestor of `HEAD`, report that no merge is needed for
that repository and move to the next one. Do not create an empty merge commit.

To inspect what is new on V4 relative to V5:

```bash
git log --oneline --decorate originV4/master --not HEAD
git diff --stat HEAD..originV4/master
```

### 2.3 Preserve local work

Local modifications are common (`ConnectionStrings.config`, workspace files, build props,
and regenerated EF files). Preserve them before pulling/merging.

```bash
git stash push --include-untracked -m "Copilot V4 merge backup YYYY-MM-DD"
```

If using a specific file list, include all modified generated EF files as well.

> Important: if model-regeneration changes are needed for compilation, ensure they are back
> in the working tree before the final build. Ideally commit regenerated model changes
> separately before the merge; otherwise stash/pop them carefully and resolve any pop conflicts.
> Never drop the stash until the merge has been verified.

### 2.4 Fast-forward V5 target, then merge V4

```bash
git pull --ff-only originV5 main
git merge --no-ff --no-edit originV4/master
```

If the merge stops with conflicts, resolve them using the rules in section 3.

### 2.5 Commit

Verify no unmerged paths and no conflict markers first, then commit with the co-author trailer:

```bash
git diff --name-only --diff-filter=U
rg -n '^(<<<<<<<|=======|>>>>>>>)' --glob '*.{cs,csproj,props,targets}' .
git add -A
git commit -m "Merge V4 changes into V5 <repo>

Co-authored-by: Copilot <223556219+Copilot@users.noreply.github.com>"
```

Only stage intended merge results. If there are deliberately preserved local unstaged changes,
stage them selectively instead of using `git add -A`.

### 2.6 Restore local work

```bash
git stash pop
```

Resolve any stash-pop conflicts, rebuild if source changed, then drop the stash only after
verification.

---

## 3. Conflict resolution rules

V5 is the modernization branch:

* EF Core instead of EF6 / EDMX
* Async APIs instead of synchronous blocking UI calls
* SDK-style `.csproj` projects
* WPF split out of platform-neutral assemblies
* Compiled EF models and generated model files

### Rule of thumb

For any conflict in already-modernized source or project files:

```bash
git restore --ours <file>
```

Then port only the **new V4 behavior/assets** into V5 form.

### 3.1 Project files (`.csproj`)

Prefer the V5 SDK-style project file. Do not reintroduce:

* `ToolsVersion="12.0"` / legacy MSBuild project headers
* `<Compile Include="...">` lists for source files that SDK-style projects include automatically
* legacy `Microsoft.CSharp.targets` imports
* EF6/EDMX build targets

After restoring the V5 file, add new V4 assets to the appropriate `ItemGroup`, for example:

```xml
<None Include="VBControlScripts\2026-12-17 22-47_aagincic.zip">
  <CopyToOutputDirectory>Always</CopyToOutputDirectory>
</None>
```

```xml
<None Include="DbScripts\iPlusMES\dbsync_2026-12-17_12-15_aagincic.sql">
  <CopyToOutputDirectory>Always</CopyToOutputDirectory>
</None>
```

The V5 files mix `/` and `\` separators in entries; follow the surrounding style.

### 3.2 Legacy EDMX files

V4 may still modify or re-add these legacy files:

* `gip.mes.datamodel/iPlusMESV4.cs`
* `gip.mes.datamodel/iPlusMESV4.Designer.cs`
* `gip.mes.datamodel/iPlusMESV4.edmx`
* `gip.mes.datamodel/iPlusMESV4.edmx.bak`

V5 uses EF Core scaffolded models instead. Delete them from the merge result:

```bash
git rm -f gip.mes.datamodel/iPlusMESV4.cs \
         gip.mes.datamodel/iPlusMESV4.Designer.cs \
         gip.mes.datamodel/iPlusMESV4.edmx \
         gip.mes.datamodel/iPlusMESV4.edmx.bak
```

### 3.3 EF6 / synchronous code → EF Core / async

Do not copy V4's old API forms into V5:

| V4 / EF6 form | V5 / EF Core form |
|---|---|
| `databaseApp.Invoice.AddObject(obj)` | `databaseApp.Invoice.Add(obj)` |
| `databaseApp.Invoice.DeleteObject(obj)` | `databaseApp.Invoice.Remove(obj)` |
| `System.Data.EntityState` | `EntityState` (EF Core) |
| `if (!entity.Nav.IsLoaded) entity.Nav.Load();` | Usually unnecessary in V5; inspect existing V5 code |
| `Messages.Question(...)` | `await Messages.QuestionAsync(...)` / `Root.Messages.QuestionAsync(...)` |
| `Messages.Exception(...)` | `await Messages.ExceptionAsync(...)` |
| `Messages.Msg(msg)` | `_ = Messages.MsgAsync(msg);` or `Messages.LogMessage...` |
| `OnSave()` in UI command | `await OnSave()` where V5 method is async |
| `Messages.Question(...)` in async command | `await ...` |
| `MessageBox.Show(...)` / WPF namespaces | async V5 message/dialog APIs |
| `Const.ContextDatabase + "\\" + X.ClassName` | Use V5's `Const.DBSetAsEnumerablePostfix` suffix where present |
| `MsgWithDetails msg = dbApp.ACSaveChanges()` | Check the V5 signature (`Msg` vs `MsgWithDetails`) and match existing V5 calls |

Examples of V4 commits that already existed in V5 in modern form:

* Storno/invoice functionality in `BSOInvoice.cs`, `BSOOutOrder.cs`, `OutOrder.cs`,
  `ACOutDeliveryNoteManager.cs`
* Facility material checks in `BSOFacilityBookCell.cs`, `FacilityManagerMaterialAcceptance.cs`,
  `ACPickingManager.cs`, `ACProdOrderManagerValidation.cs`
* Async BSO commands and `Messages.*Async` calls

### 3.4 WPF split assemblies

V4 assemblies sometimes contain WPF namespaces in otherwise platform-neutral projects. V5
strictly separates them into `*wpf` assemblies so the core assemblies can run headless and
cross-platform.

If V4 code references WPF namespaces (`System.Windows.*`, WPF controls, dispatchers, etc.):

* put/keep that code in the corresponding `*wpf` assembly
  (e.g. `gip.mes.reporthandlerwpf`, `gip.bso.saleswpf`)
* do not re-add WPF dependencies to the non-WPF V5 assembly

### 3.5 Partial entity classes and duplicate members

V4 partial entity classes may conflict semantically with V5 partial classes even when Git
does not report a textual conflict.

Always inspect auto-merged source changes with:

```bash
git diff --cached HEAD -- 'gip.mes.datamodel/Entity*/*.cs'
```

Watch for:

* duplicate method definitions (for example duplicate `OnPropertyChanged` overrides)
* duplicate property assignments in `CopyFrom(...)`
* missing EF Core attributes (for example `Const.DBSetAsEnumerablePostfix`)
* new members that reference database columns absent from `EFModels/`

If V4 adds behavior to a method that already exists in V5, merge the behavior into the single
V5 method instead of keeping both definitions. Example from a prior merge:
`Facility.OnPropertyChanged` already existed in V5; the V4 `Material == null` cleanup logic
was appended to the existing V5 override.

### 3.6 EF Core `[NotMapped]` audit

V4 developers sometimes add public properties/fields to partial entity classes without
`[NotMapped]`. V5 EF Core may throw an exception when querying such properties.
**Always audit merge-added partial entity members:**

1. Look for new public properties in `gip.mes.datamodel/Entity*/*.cs` (and
   `gip.core.datamodel/Entity*/*.cs` when relevant).
2. Check whether the property exists in the generated `EFModels/<Entity>.cs` and
   `EFCompiledModels/<Entity>EntityType.cs`.
3. If it is not mapped in the generated model, add `[NotMapped]` above the public property.
4. Private backing fields (for example `_DescField1`) do **not** need `[NotMapped]`; EF maps
   public properties, not private fields.
5. `Entity*` folders also contain non-entity/helper classes (`FacilityChargeModel`,
   `PartslistExpand`, `BatchCreateModel`, etc.). Only audit classes that exist in `EFModels/`.

Historical finding: `Partslist.DescField1` was added in V4 without `[NotMapped]` and was fixed
by adding `[NotMapped]` to the public property. The private `_DescField1` field did not need an
attribute.

### 3.7 Known V5 compile-fix patterns

When V4 introduces a call using an old signature, adapt it to the V5 API:

* Collection navigation loads require the reference and owner entity:
  `Entity.Collection.AutoLoad(Entity.CollectionReference, Entity);`
  and `Entity.AutoRefresh()` for refreshes.
* `ProdOrderPartslistPlanWrapper` requires the configuration argument
  (`suggestAlternativeUnit`); create wrappers after the compiled query returns entities,
  because `EF.CompileQuery` must not depend on instance properties.
* `PlanningMRManager.GetConsumptionModel(...)` expects a `Material` object, not a material
  number string.
* Fire-and-forget async UI calls use `_ = SomeAsyncMethod();` only when V5 code intentionally
  does not await; otherwise await them.
* `ProdOrder.RecalcActualQuantitySP` may need a V5 overload matching V4's argument count.

---

## 4. Validation

Do not rely on a full solution build. The full V5 solution can contain unrelated pre-existing
failures (iOS workload packs, installer duplicate `InitializeComponent`, duplicate
`Xaml.Behaviors` versions). Build targeted projects sequentially to avoid shared-output file
locks (`MSB3026`).

For `iPlusMES`, at minimum build the merged data model and affected projects:

```bash
cd /home/damir/SHARED/Devel/iPlusGit/V5/iPlusMES
dotnet build gip.mes.datamodel/gip.mes.datamodel.csproj --no-restore -v:minimal
```

Then build each project touched by the merge, sequentially. Example:

```bash
for p in \
  gip.mes.facility/gip.mes.facility.csproj \
  gip.bso.facility/gip.bso.facility.csproj \
  gip.bso.manufacturing/gip.bso.manufacturing.csproj \
  gip.bso.sales/gip.bso.sales.csproj \
  gip.mes.processapplication/gip.mes.processapplication.csproj; do
  dotnet build "$p" --no-restore -v:minimal || break
done
```

For `iPlus`, build the affected core projects (for example
`gip.core.datamodel`, `gip.core.processapplication`, `gip.core.layoutengine`).

Final checks:

```bash
git status --short --branch
git diff --name-only --diff-filter=U          # must be empty
rg -n '^(<<<<<<<|=======|>>>>>>>)' --glob '*.{cs,csproj,props,targets}' .
git diff --check                               # scope to changed files if EF files have pre-existing whitespace
```

Some legacy source files are encoded as `cp1252`; if a script reads them as UTF-8, fall back to
`cp1252` instead of failing or rewriting the encoding.

---

## 5. Reporting the result

After both repositories are processed, report:

* Whether `iPlus` had new V4 commits or was already up to date.
* The `iPlusMES` merge commit and the V4 tip merged.
* Conflict resolution decisions and any ported V4 assets.
* EF model/DB script notes (which schema script was new and whether it was applied).
* Build results per targeted project.
* Any restored local changes.
* State clearly that nothing was pushed.

---

## 6. Fresh-session prompt template

When starting a new merge session, provide this document and a prompt such as:

> Read `docs/KnowledgeBaseForAI/iplus-v4-to-v5-merge-workflow.md`. There are new commits on
> V4. Merge them from `originV4/master` into V5 `main` again, first `iPlus` and then
> `iPlusMES`. Check first whether `iPlus` has anything new. Preserve my local changes, resolve
> conflicts according to the workflow, run targeted builds, and do not push.

Before starting, verify the user has already updated SQL Server with the new MSSQL scripts and
run both `iPlusModelUpdate.sh` scripts as described in section 1.
