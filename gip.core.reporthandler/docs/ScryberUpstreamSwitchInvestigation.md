# Scryber upstream switch investigation

Status (2026-12-23): **switched to the official `Scryber.Core 9.11.0` package** (was
`iPlus.Scryber.Core 9.6.0.2` fork package). 9.11.0 fixed the #179 crash that blocked the
switch; the switch was tested by Damir and **confirmed working** (nested offer report
renders with the old fork look) once the template uses `<iframe data-content=...>` with
`style-passthrough any` in the `allow` attribute. `div` is no longer allowed for whole
documents. A follow-up comment about `inner-style any` not applying the embedded
document's own head styles was drafted in
`/home/damir/SHARED/Devel/iPlusGit/Misc/scryber-switch-probe/GITHUB_COMMENT_inner_style.md`.

Status update (2026-12-23): the last visual regression — base64 PNG images in the line
design not rendering — was traced to iPlus pinning `SixLabors.ImageSharp 4.1.3` while the
official `Scryber.Core` package is compiled against `SixLabors.ImageSharp 3.1.12` (see §7,
"ImageSharp version requirement"). `Directory.Packages.props` now pins `3.1.12` for the
NuGet path (`UseAvaloniaFork != True`) and keeps `4.1.3` only for the patched fork DLLs.

This document summarizes everything an AI agent (or human) needs to know to pick up the
topic without re-doing the research. Companion artifacts live in
`/home/damir/SHARED/Devel/iPlusGit/Misc/scryber-switch-probe/` (self-contained probe app,
now a regression check) and `GITHUB_COMMENT.md` (the comment posted to #179).

## 1. Current state

| Item | Value |
|---|---|
| NuGet in use | **`Scryber.Core 9.11.0`** + **`Scryber.Core.OpenType 9.11.0`** (official upstream, released 2026-11-26) |
| Package switch points | [Directory.Packages.props](../../Directory.Packages.props) (`Scryber.Core`, `Scryber.Core.OpenType` versions; `iPlus.Scryber.Core` entry kept for reference) + [gip.core.reporthandler.csproj](../gip.core.reporthandler.csproj) (`PackageReference Include="Scryber.Core"` when `$(UseAvaloniaFork) == 'False'`) |
| Fork | `iplus-framework/scryber.core`, local checkout `/home/damir/SHARED/Devel/iPlusGit/V5/scryber.core`, remotes `origin`=fork, `upstream`=richard-scryber/scryber.core |
| Fork HEAD | `c76fda48` = upstream master (`4fdd7afb`) + exactly **two** iPlus commits (`007b9579` PageNumbers guard, `f98514a` whole-document `data-content` normalization) — no longer needed with 9.11.0 |
| Fork build mode | `UseAvaloniaFork == True` imports `../build/ScryberInclude.props` (local DLL references + `Scryber.Core.OpenType` package); still works, but no longer the default path |
| iPlus package `iPlus.Scryber.Core 9.6.0.2` | old own fork package — not referenced by csproj anymore |
| `SixLabors.ImageSharp` | `3.1.12` when `$(UseAvaloniaFork) != 'True'` (must match the official Scryber package), `4.1.3` when `$(UseAvaloniaFork) == 'True'` (fork DLLs were patched for ImageSharp 4.x). Both `PackageVersion` entries are conditional in [Directory.Packages.props](../../Directory.Packages.props); the NuGet audit suppressions for 3.1.12 were restored |

## 2. Why we embed full HTML documents at all

Offer/invoice printing: ONE main HTML template + header design (`XMLDesignStart`) +
footer design (`XMLDesignEnd`) + per-position line designs (`OutOfferPos.XMLDesign`,
~200 KB Quill documents incl. `<style>` blocks). The designs are **complete documents**
(`<!doctype html><html>…</html>`), stored in DB `gipSoftV5` (example offer:
`OutOfferNo 10000175` → `OutOfferID 577F5E54-E799-49D8-8B4C-C2EB9425D66B`).

The main template (DB: `ACClassDesign` `ACIdentifier = 'OfferHtmlEn'`, class
`BSOOutOffer`) binds them with iPlus data-context paths:

```html
<div data-content="{{vb.Get('CurrentOutOffer/XMLDesignStart')}}" data-content-type="text/html" data-content-action="append"></div>
{{#each OutOfferPosDataList}}
  <div class="pos-design-content" data-content="{{this.XMLDesign}}" data-content-type="text/html" data-content-action="append"></div>
{{/each}}
<div data-content="{{vb.Get('CurrentOutOffer/XMLDesignEnd')}}" data-content-type="text/html" data-content-action="append"></div>
```

(The `vb.Get(...)` paths are rewritten at render time by
`ScryberReportEngine.NormalizeLegacyVbGetExpressions` into `model.CurrentOutOffer.XMLDesignStart` etc.)

## 3. Required template change for 9.11.0: `div` → `iframe`

Since 9.11.0 binding a whole HTML document into anything other than `iframe` logs

> The data-content of the '…' component is a whole html document, which can only be bound
> into an iframe. Use `<iframe data-content='...'>` for a complete document, or bind only
> the content of its body.

and drops the content in Lax conformance (exception `PDFDataException` in Strict). iPlus
parses with the default conformance (Lax), so a `div` silently loses the design.

Replace the three `div data-content` elements with `iframe`:

```html
<iframe data-content="{{vb.Get('CurrentOutOffer/XMLDesignStart')}}" data-content-type="text/html" data-content-action="append"
        allow="inline-styles any; style-passthrough any; inner-style any; inner-images any; inner-navigation any"></iframe>

{{#each OutOfferPosDataList}}
  <iframe class="pos-design-content" data-content="{{this.XMLDesign}}" data-content-type="text/html" data-content-action="append"
          allow="inline-styles any; style-passthrough any; inner-style any; inner-images any; inner-navigation any"></iframe>
{{/each}}

<iframe data-content="{{vb.Get('CurrentOutOffer/XMLDesignEnd')}}" data-content-type="text/html" data-content-action="append"
        allow="inline-styles any; style-passthrough any; inner-style any; inner-images any; inner-navigation any"></iframe>
```

Notes / gotchas:

- **Style isolation ("font is very large")**: an `<iframe>` blocks the parent document's
  CSS by default (`style-passthrough` default `none`). With just the previous allow string
  the embedded designs fall back to Scryber's standard **24pt** font (from
  `Document.FillStdStyleValues`), i.e. body text renders at 24pt instead of the template's
  11pt and all parent helper classes (`.pos-design-content …`) stop applying.
  **`style-passthrough any` is required** to get the fork look back (verified with the
  probe: 11pt text, parent CSS applies, 5 pages instead of 12).
- `inner-style any` keeps `<style>` blocks of the embedded document, but **in 9.11.0 and
  9.12.2 it does NOT make a complete bound document's head styles apply**:
  - `WrapContentsInArticle` (used with `outer-html` at its default `none`) copies only
    `doc.Body.Contents` — the `<head>` (and its `<style>`) is dropped.
  - `WrapContentsInSpoofDocument` (used with `outer-html any`) inserts the head styles
    into the spoof document with `style.Visible = false`, and `HTMLStyle.OnDataBound`
    calls `DisableInnerStyles()` when not visible → style group stays disabled; the
    `FrameStyles` merge in `HTMLiFrame.GetAppliedStyle` does not apply them either.
  Verified with a synthetic inner document (`body{font-family:Courier;font-size:7pt}
  p{color:#f00}`) across all `allow` combinations on 9.11.0: only `style-passthrough any`
  changes the output (parent CSS). ⇒ Keep the design CSS in the main template `<head>`
  (that is what the old fork effectively did too — it extracted only body content). If a
  design has its own head CSS that the main template does not have, it will be lost; move
  those rules into the main template head (or report to upstream).
- `inner-images any` is needed for the `<img>` in line designs (e.g. `xmlline1.html`).
- `inline-styles any` is needed for the Quill `style="…"` spans (`color`, `background`...).
- `data-passthrough` stays at its default (`none`): the inner design documents are static
  and must not be bound with the outer data stack — also stops expressions inside them
  from running.
- `allow="outer-html any"` keeps the full `<html><head>` structure inside a spoof
  document; leave it off (default) to reduce to the `<body>` content (no benefit here).
- `data-content-type` / `data-content-action` behave the same as on a div (iframe
  implements `DoBindContentIntoComponent` and `EnsureBodyContent` itself, unwrapping a
  whole document even with whitespace around it — the 9.11.0 fix).
- 9.11.0 breaking changes that can shift layouts vs the fork: CSS-based list indentation
  and markers, SVG image percentage sizing, CSS transform layout, shrink-to-fit for
  absolute/inline-block elements without width.
- Other DB designs are not affected (only `OfferHtmlEn` contains `data-content`; other
  designs reference XML designs for the old non-Scryber (V4/combit) path).

## 4. What happened before 9.11.0 (root cause, for reference)

Official packages 9.8.0, 9.9.1, 9.10.0 and 9.11.0-beta.1 failed with:

```
System.ArgumentNullException: Value cannot be null. (Parameter 'No Current group on the
stack to unregister. Make sure Register is always called first')
   Scryber.Components.PageNumbers.UnRegister
   → PDFLayoutDocument.UnRegisterPageNumbering
   → LayoutEnginePage.UnRegisterPageNumbering
```

Richard's diagnosis (issue #179, 2026-11-20): after parsing a `data-content` document the
code returned the wrong first component when there was whitespace between `<!doctype>` and
`<html>` — so a whole document was treated as a fragment and inserted like ordinary
`data-content` content, causing the page-number crash. Fixed in **9.11.0-beta.2**
(`HTMLiFrame.EnsureBodyContent` / `FindDocument` loops over top-level content and returns
the actual `HTMLDocument`, `Scryber.Components/Html/Components/HTMLiFrame.cs`). In
9.11.0 the `VisualComponent.IsWholeDocument` check also reports the clear error for
non-iframe elements (see §3).

Earlier probe findings (still true, kept for reference):

- `R-real-div` / `R-real-iframe` / `R-no-pn-div` crashed; `S-simple-param` (identical
  content bound via plain params `{{Content}}`) rendered → the trigger correlated with
  relative bindings/`{{#each}}` + whole-document data, not with the content or page
  numbers. That was because the bound data (a full document string) was parsed and laid
  out as a fragment; the fix unwraps it in the iframe.
- Our fork commits `007b9579` (PageNumbers.UnRegister guard) and `f98514a`
  (`VisualComponent` whole-document normalization + `PropertyExpression` null-parent
  guard) made all four cases work before 9.11.0. They are obsolete now.

## 5. iPlus side pipeline (why templates look the way they do)

`gip.core.reporthandler/Scryber/ScryberReportEngine.cs`:

- `RenderPdf`: template → `NormalizeLegacyVbGetExpressions` → `NormalizeBarcodeElementsForPdf`
  → `ResolveTemplateResourceParams` → `Document.ParseHtmlDocument` → `BindReportData`
  (params: `model`, `reportData`, `values`, resource values, plus `vb=` VBContentValueResolver)
  → `SaveAsPDF`.
- `NormalizeLegacyVbGetExpressions` (≈ line 479 / 886) rewrites legacy
  `vb.Get('OutOffer.OutOfferNo')` into dotted expressions. Explicit roots (`model`,
  `values`, `reportData`) → dotted path; legacy root keys (e.g. `OutOfferPosDataList`)
  stay as document values; anything else gets prefixed with `model.`.
  ⇒ **Do not** use `vb.Get(...)` in templates outside iPlus's preprocessor — upstream
  Scryber cannot compile it ("Unrecognised token 'Get'"); the iPlus preprocessor makes it
  work.

## 6. iframe/embed cheat sheet (upstream 9.11.0)

`HTMLiFrame` (`Scryber.Components/Html/Components/HTMLiFrame.cs`, `[PDFParsableComponent("iframe")]`)
extends `Div`; it overrides `DoBindContentIntoComponent` to parse `data-content` and
unwraps a complete document to its `<body>` content (in an `HTMLArticle`; the full outer
HTML is kept only with `outer-html`). `embed` requires `src`, no `data-content` —
**`iframe` is the element for our case**.

`allow` permission keys (`DocumentPermissionsPolicy.cs`, `PermissionsPolicy.*Key`), values
`any` | `none` | `self`:

| key | meaning | default |
|---|---|---|
| `inline-styles` | allow `style="..."` attributes in inner content | `any` |
| `inner-style` | allow `<style>` blocks in inner content | `none` |
| `inner-link` | allow `<link>` in inner content | `none` |
| `inner-images` | allow `<img>` in inner content | `any` |
| `inner-navigation` | allow `<a href>` in inner content | `any` |
| `inner-frames` | allow nested `<iframe>`/`embed`/`object` | `none` |
| `inner-forms` | allow `<form>`/`input`/`select`/`button` | `none` |
| `outer-html` | keep the whole document (spoof document) instead of only `<body>` | `none` |
| `style-passthrough` | let outer CSS reach the inner content | `none` |
| `data-passthrough` | let the outer data stack/params be visible in inner content | `none` |

Default policy string: `inline-styles any; inner-images any; inner-navigation any`.

## 7. Verification done

- Probe (`/home/damir/SHARED/Devel/iPlusGit/Misc/scryber-switch-probe`, `dotnet run -c Release`)
  on official `Scryber.Core 9.11.0` + `OpenType 9.11.0`: all cases OK
  (`R-real-div`/`R-no-pn-div` render 5 KB with content dropped; `R-real-iframe` 149 KB,
  12 pages, 24pt fallback font; `R-iframe-innerstyle-only` same; `R-iframe-recommended`
  140 KB, 5 pages, 11pt font like the fork; `S-simple-param` 5 KB).
- Synthetic iframe style matrix (`/tmp` scratch, not archived): only `style-passthrough any`
  applies CSS to embedded content; `inner-style any` never applies the inner `<style>`.
- Fork baseline rendered with the old 9.6.0.2 fork DLLs: `<h1>Zamjena MESa</h1>` was 36pt
  (Scryber h1 default) and body text 11pt — the same as iframe + `style-passthrough any`.
- `dotnet build gip.core.reporthandler/gip.core.reporthandler.csproj -c Release` succeeds
  against `Scryber.Core 9.11.0` (no compile changes required in iPlus code).
- Resolved `obj/project.assets.json`: `Scryber.Core/9.11.0`, `Scryber.Core.OpenType/9.11.0`.
- Note: official package no longer ships `Scryber.Components.Mvc.dll` (fork only). iPlus
  does not use it.

### ImageSharp version requirement (PNG images silently missing)

Symptom: after switching to 9.11.0 + `style-passthrough any`, an
`<img src="data:image/png;base64,...">` in the line design produced no image in the PDF
(no error shown; PDF ~13 KB instead of ~140 KB, `pdfimages -list` showed no image).

Cause: **`Scryber.Core 9.11.0` (and 9.12.2) is compiled against `SixLabors.ImageSharp 3.1.12`**,
but iPlus's `Directory.Packages.props` had been bumped to `SixLabors.ImageSharp 4.1.3`
(commit `f44f1351`, Nov 18; the local fork master was patched for v4 in `05edae66`).
ImageSharp 4.x changed `PngMetadata.ColorType` from `PngColorType?` to `PngColorType`, so
Scryber's `ImageFactoryPng` throws at runtime:

```
System.MissingMethodException: Method not found:
'System.Nullable`1<SixLabors.ImageSharp.Formats.Png.PngColorType>
 SixLabors.ImageSharp.Formats.Png.PngMetadata.get_ColorType()'
```

- In **Lax** conformance (`Document.ParseHtmlDocument(TextReader)`, what iPlus uses) the
  exception is swallowed and the image component is silently dropped.
- In **Strict** conformance the image fails with
  `PDFMissingImageException: The image path could not be resolved, or the image could not
  be loaded from path 'data:image/png;base64,...'` (at
  `Scryber.Components.Image.InitImageXObject`).
- Reproduced in the probe with an explicit `<PackageReference Include="SixLabors.ImageSharp"
  Version="4.1.3" />` (plus `sixlabors.lic` and `AssemblyName=gip.core.reporthandler`,
  required by ImageSharp 4's build-time license validation). With the default transitive
  `3.1.12` the 1280x720 PNG is embedded and `pdfimages -list` shows it.

Fix in iPlus: conditional `PackageVersion` in `Directory.Packages.props` — `3.1.12` when
`UseAvaloniaFork != True` (official `Scryber.Core`), `4.1.3` when `UseAvaloniaFork == True`
(fork DLLs expect v4 APIs). The `NuGetAuditSuppress` entries for 3.1.12 advisories
(`GHSA-j9gm-c75j-xc9q`, `GHSA-gwg2-r3hj-4w44`, `GHSA-j3p4-wp97-rph4`,
`GHSA-jjfr-hcj7-qf5w`, `GHSA-wmxv-xphr-5c9g`, `GHSA-v76p-62qx-wwq2`) were restored.
`gip.core.reporthandler/sixlabors.lic` stays (only needed for the fork / ImageSharp 4 build).

Checked after the fix: `dotnet restore` of `gip.mes.client.avui.Desktop` resolves
`SixLabors.ImageSharp/3.1.12`, Release build of the desktop app succeeds and the output
folder contains `SixLabors.ImageSharp.dll` 3.1.12 + official `Scryber.*.dll` 9.11.0. The
probe with `3.1.12` renders the line-design PNG again.

Open upstream topic (nice to raise with Richard): Scryber depends on ImageSharp 3.1.12,
which has known advisories (incl. GHSA-j9gm-c75j-xc9q for untrusted image input). Supporting
ImageSharp 4.x in Scryber would let consumers take the security fixes. Until then, any
consumer with a central ImageSharp version > 3.x will silently lose images.

Upstream status on ImageSharp (as of 2026-12-23):
- [issue #190 "SixLabours.ImageSharp Vulnerability"](https://github.com/richard-scryber/scryber.core/issues/190) — Richard (2026-10-09): 3.1.12 fixes the older 2.1.10 advisories but is still
  flagged by scanners; the reachable ones are TIFF decoding (CVE-2026-106116/106117/106118).
  ImageSharp 4 "requires a licence key at build time for projects that reference it
  directly. That applies to Scryber's own build, not to you: packages that consume it
  transitively need no key." (4.x adds the `SixLabors_ValidateLicense` MSBuild target; the
  license terms themselves are still the "Six Labors Split License v1.0, June 2022" in
  both 3.1.12 and 4.1.3.)
- Richard (2026-12-16, same issue): plan for **Scryber v10** — `Scryber.Core` drops the
  direct ImageSharp dependency (JPEG and most PNG handled in core); ImageSharp 4.1.x
  becomes an optional add-on package (injectable via image factory config, no licence key
  needed by consumers); TFM.Imaging (pure managed, PR #205) as a second option. So the
  3.1.12 pin is a temporary upstream constraint; re-check v10 when released before
  changing iPlus's ImageSharp pin.
- [issue #171](https://github.com/richard-scryber/scryber.core/issues/171) — moved Scryber
  from ImageSharp 2.x directly to 3.1.12 (v9.5.0.0-alpha, 2026-05-01).

## 8. Open steps / test checklist

1. Update the `OfferHtmlEn` template in DB (`ACClassDesign.XMLDesign`) — or in the iPlus
   designer — with the `div` → `iframe` + `allow` changes from §3.
2. Rebuild the client app (so the old fork Scryber DLLs in the output folders are
   replaced by 9.11.0 and `SixLabors.ImageSharp 3.1.12` — see §7) and print offer `10000175`
   (and an invoice) to compare visually with the fork output: header/footer fonts, table
   layout, the line-design base64 PNG image, page breaks.
3. Check page-numbering/footer still renders (issue #181 was fixed by the 9.11.0 change).
4. Watch for behaviour changes of 9.11.0 that can affect existing templates: SVG image
   percentage sizing (breaking), list indentation/bullets, CSS transform layout, shrink-to-fit
   for absolute/inline-block without width (see 9.11.0 release notes).
   Strict mode is not usable with the current designs: `Document.ConformanceMode =
   ParserConformanceMode.Strict` fails on CDATA in `data-content` (`The default element
   does not support CDATA content`); keep the default Lax mode used by iPlus.
5. If all good: consider whether to also update `iPlus.Scryber.Core` package or remove it,
   and whether the fork repo/branches are still needed.
6. Newer versions exist than 9.11.0: `9.12.0`, `9.12.1`, `9.12.2` (released after
   9.11.0) — optional upgrade after the 9.11.0 test. They still depend on ImageSharp
   3.1.12 (checked in the fork source tag `v9.12.2`).
7. Optional upstream issue: official Scryber only works with ImageSharp 3.x; consumers on
   4.x lose all images silently. Worth mentioning to Richard.

## 9. Re-running the probe

```
cd /home/damir/SHARED/Devel/iPlusGit/Misc/scryber-switch-probe
dotnet run -c Release
```

Self-contained: `designs/xmlstart.html`, `xmlend.html`, `xmlline1.html` are the real
designs of offer 10000175; `main_report.html` / `main_report_iframe.html` are the real
main template (div/iframe variants); `Program.cs` drives the cases and writes PDFs to
`output/`.

## 10. DB access for new design samples

```
/opt/mssql-tools18/bin/sqlcmd -S gipDLVmSQL1.incus -d gipSoftV5 -U gip -P <pw> -C -Q "..."
```

Connection details: `gip.mes.client.avui.Desktop/ConnectionStrings.config`. Tables:
- main template: `ACClassDesign` (`ACIdentifier = 'OfferHtmlEn'` / `'InvoiceEn'`, etc.),
  class `ACClass.ACIdentifier = 'BSOOutOffer'` / `'BSOInvoice'`
- designs: `OutOffer.XMLDesignStart/XMLDesignEnd`, `OutOfferPos.XMLDesign` (filter
  `OutOfferID = 577F5E54-E799-49D8-8B4C-C2EB9425D66B` for the sample offer), same for
  `Invoice`/`InvoicePos`.
