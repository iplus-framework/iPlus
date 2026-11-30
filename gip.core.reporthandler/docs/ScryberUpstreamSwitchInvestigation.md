# Scryber upstream switch investigation (2026-02)

Status: **switch from fork to official richard-scryber/scryber.core is NOT yet possible.**
This document summarizes everything an AI agent (or human) needs to know to pick up the
topic without re-doing the research. Companion artifacts live in
`/home/damir/SHARED/Devel/iPlusGit/Misc/scryber-switch-probe/` (self-contained repro app +
GitHub comment draft).

## 1. Current state

| Item | Value |
|---|---|
| Fork | `iplus-framework/scryber.core`, local checkout `/home/damir/SHARED/Devel/iPlusGit/V5/scryber.core`, remotes `origin`=fork, `upstream`=richard-scryber/scryber.core |
| Fork HEAD | `c76fda48` = upstream master (`4fdd7afb`) + exactly **two** iPlus commits |
| Fork commit 1 | `007b9579` — `PageNumbers.UnRegister`: empty registration stack → log + return instead of `ArgumentNullException` (#181 crash guard) |
| Fork commit 2 | `f98514a` — `VisualComponent`: normalize *full HTML documents* (`<!doctype>`…`</html>`) passed via `data-content` before parsing; `PropertyExpression` returns `null` on null parent instead of throwing |
| NuGet in use | `iPlus.Scryber.Core 9.6.0.1` (own published package of the fork) |
| Package switch point | [Directory.Packages.props](../../Directory.Packages.props) (Scryber version) + [gip.core.reporthandler.csproj](../gip.core.reporthandler.csproj) (PackageReference vs. `../build/ScryberInclude.props` local-DLL mode via `$(UseAvaloniaFork)`) |
| Upstream latest researched | Scryber.Core 9.8.0 / 9.9.1 / 9.10.0 (stable) and 9.11.0-beta.1; **9.10.0 pairs with Scryber.Core.OpenType 9.7.5** |

Relevant upstream history: issue
[#179](https://github.com/richard-scryber/scryber.core/issues/179) (nested full-HTML
documents via `data-content` → closed with "use `iframe`/`embed`"), PR
[#180](https://github.com/richard-scryber/scryber.core/pull/180) (closed, not merged),
issue [#181](https://github.com/richard-scryber/scryber.core/issues/181)
(PageNumbers `ArgumentNullException` → closed 2026-08-13 but the fix **never merged**).
Upstream docs for iframe/embed:
<https://paperwork.help/paperwork.core/reference/htmltags/elements/html_iframe_embed_element.html>

## 2. Why we embed full HTML documents at all

Offer/invoice printing: ONE main HTML template + header design (`XMLDesignStart`) +
footer design (`XMLDesignEnd`) + per-position line designs (`OutOfferPos.XMLDesign`,
~200 KB Quill documents incl. `<style>` blocks). The designs are **complete documents**
(`<!doctype html><html>…</html>`), stored in DB `gipSoftV5` (example offer:
`OutOfferNo 10000175` → `OutOfferID 577F5E54-E799-49D8-8B4C-C2EB9425D66B`).

The main template references them through iPlus data-context bindings:

```html
<div data-content="{{model.CurrentOutOffer.XMLDesignStart}}" ...></div>
{{#each model.OutOfferPosDataList}}
  <div data-content="{{this.XMLDesign}}" data-content-type="text/html"></div>
{{/each}}
```

## 3. The blocker: upstream crashes with relative bindings

Deterministic on official **9.8.0, 9.9.1, 9.10.0, 9.11.0-beta.1**:

```
System.ArgumentNullException: Value cannot be null. (Parameter 'No Current group on the
stack to unregister. Make sure Register is always called first')
   Scryber.Components.PageNumbers.UnRegister
   → PDFLayoutDocument.UnRegisterPageNumbering
   → LayoutEnginePage.UnRegisterPageNumbering
```

Key experimental findings (all with real DB content, see probe `README.md` table):

- Content on `<div data-content>` → crash. Content on `<iframe data-content>` (the
  element upstream recommends) → **same crash**. Removing `page-number`/`page-count`
  → still crashes.
- **Identical** layout and content, but bound via plain params
  (`doc.Params["Content"]=…`, `{{Content}}` / `{{LineDesign}}`) → **renders fine** on
  official upstream, also through `iframe`.
- ⇒ The trigger correlates with the *binding shape* (`model.X.Y` / `this.X` relative
  paths resolved against host-supplied `doc.Params["model"]` and `{{#each}}` scopes),
  not with the embedded content. Exact upstream code path not fully isolated — the #181
  guard makes it go away, which is why the fork works.

## 4. iPlus side pipeline (why templates look the way they do)

`gip.core.reporthandler/Scryber/ScryberReportEngine.cs`:

- `RenderPdf`: template → `NormalizeLegacyVbGetExpressions` → `NormalizeBarcodeElementsForPdf`
  → `ResolveTemplateResourceParams` → `Document.ParseHtmlDocument` → `BindReportData`
  (params: `model`, `reportData`, `values`, resource values, plus `vb=` VBContentValueResolver)
  → `SaveAsPDF`.
- `NormalizeLegacyVbGetExpressions` (≈ line 479 / 886) rewrites legacy
  `vb.Get('OutOffer.OutOfferNo')` into dotted expressions. Explicit roots (`model`,
  `values`, `reportData`) → dotted path; legacy root keys (e.g. `OutOfferPosDataList`)
  stay as document values; anything else gets prefixed with `model.`.
  ⇒ **Do not** use `vb.Get(...)` in templates for upstream-targeted work even though it
  binds today — upstream cannot compile it ("Unrecognised token 'Get'"); only the iPlus
  preprocessor makes it work.

## 5. iframe/embed cheat sheet (for the future switch)

`HTMLiFrame` (`Scryber.Components/Html/Components/HTMLiFrame.cs`, upstream) is a `Div`
subclass with `[PDFParsableComponent("iframe")]`; it overrides `DoBindContentIntoComponent`
to parse `data-content` and, for complete documents, reduces to `<body>` content unless
permission says otherwise. `embed` requires `src`, no `data-content` — **`iframe` is the
element for our case**.

Template change recipe (div → iframe):

```html
<iframe data-content="{{model.CurrentOutOffer.XMLDesignStart}}"
        data-content-type="text/html"
        data-content-action="append"
        allow="inline-styles any; inner-images any; inner-style any;
               inner-navigation any; style-passthrough any"></iframe>
```

- Default `allow`: `inline-styles any; inner-images any; inner-navigation any`.
- Quill designs contain `<style>` blocks → **`inner-style any` is required** to keep them.
- `style-passthrough any` lets outer document CSS reach the embedded content.
- `data-content-action="append"` keeps surrounding static content of the div.
- Full permission list (10 keys): see `DocumentPermissionsPolicy` in upstream.

## 6. What has to happen before we can switch

1. Upstream merges an #181-equivalent guard (or tells us the binding-shape trigger and we
   adapt the iPlus binding emission accordingly).
2. Full-HTML-document `data-content` normalization (fork commit `f98514a`) is either
   unnecessary with `iframe` (verify with probe on a fixed upstream) or merged.
3. Then: `Directory.Packages.props` → `Scryber.Core 9.10.0` + `Scryber.Core.OpenType 9.7.5`,
   csproj → plain PackageReference, delete fork builds; visual regression test of offers
   (e.g. 10000175) incl. fonts/labels/barcodes.

## 7. Re-running the probe

```
cd /home/damir/SHARED/Devel/iPlusGit/Misc/scryber-switch-probe
dotnet run -c Release
```

Self-contained: `designs/xmlstart.html`, `xmlend.html`, `xmlline1.html` are the real
designs of offer 10000175; `main_report.html` / `main_report_iframe.html` are the real
main template (div/iframe variants); `Program.cs` drives four cases and writes PDFs to
`output/`. Expected outcome on current upstream: three FAILED cases (PageNumbers crash),
`S-simple-param` OK. When a new upstream release renders all four cases, the switch test
is green. `GITHUB_COMMENT.md` in that folder is the ready-to-paste comment for
re-raising #179/#181.

## 8. DB access for new design samples

```
/opt/mssql-tools18/bin/sqlcmd -S gipDLVmSQL1.incus -d gipSoftV5 -U gip -C -Q "..."
```

Connection details: `gip.mes.client.avui.Desktop/ConnectionStrings.config`. Tables:
`OutOffer.XMLDesignStart/XMLDesignEnd`, `OutOfferPos.XMLDesign` (filter
`OutOfferID = 577F5E54-E799-49D8-8B4C-C2EB9425D66B` for the sample offer).
