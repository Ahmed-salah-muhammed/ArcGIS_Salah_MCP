# The Salah MCP ribbon

[← Back to the README](../README.md)

Once the **SalahAIBridge** add-in is installed ([download the latest release](https://github.com/Ahmed-salah-muhammed/ArcGIS_Salah_MCP/releases/latest), close ArcGIS Pro and
double-click the file), a **Salah MCP** tab appears on the ArcGIS Pro ribbon. Its seven buttons are in three
groups, **Live Bridge**, **Portal** and **Web App**, so the publish, web app and deploy steps also work with one
click and no assistant. Every button is always enabled: this is a local tool, with no sign-in, key or licence in
front of the ribbon. The buttons run this package with ArcGIS Pro's Python, so the server has to be installed too
([Quick start, step 1](../README.md#1-install-the-server)).

![The Salah MCP ribbon tab in ArcGIS Pro](images/ribbon.png)

| Button | Group | What it does |
| --- | --- | --- |
| **Stop Server / Start Server** | Live Bridge | Shows whether the bridge is running and switches it. It runs from the moment ArcGIS Pro opens |
| **Ping** | Live Bridge | Checks the bridge and shows what the assistant sees: project, maps, layouts, add-in version |
| **Zoom to Layer** | Live Bridge | Zooms the active map to the layer selected in the Contents pane, or to the first visible layer |
| **Publish** | Portal | Publishes the layers you tick as feature, tile or vector tile layers, with an optional web map |
| **Create Web App** | Web App | Generates a static Maps SDK for JavaScript app and previews it on this computer |
| **Create Dashboard** | Web App | Generates an interactive dashboard and previews it on this computer |
| **Deploy Web App** | Web App | Pushes a generated app to a public GitHub repository and can publish it with GitHub Pages |

Every dialog follows ArcGIS Pro's theme, opens over the ArcGIS Pro window, and has a **Cancel** that really stops
the work. Long jobs (Publish, Deploy) can be sent away with **Hide**; a notification tells you when they finish.
What you did from the ribbon is also left for the assistant: ask it to carry on ("deploy what I just published")
and it reads the item ids, folders and addresses with `live_get_request`.

Icons are generated from the official [Calcite Design System](https://developers.arcgis.com/calcite-design-system/icons/)
set (plus GitHub's Octicons for the Deploy mark): see `SalahAIBridge/Images/make_icons.py`.
(The **Zoom to Layer** icon ships as-is and is not produced by that script.)

## Live Bridge: Stop / Start Server, Ping and Zoom to Layer

The bridge is a small HTTP listener inside ArcGIS Pro (`127.0.0.1:2026`, this computer only, no token). It is
what lets the `live_*` tools, and so Claude or Antigravity, work in the map you are looking at. It starts by
itself when ArcGIS Pro opens.

![Ping: the bridge is running, with the open project, the number of maps and layouts and the add-in version](images/ping.png)

- **Stop Server / Start Server** shows the real state: it reads **Stop Server** (and is highlighted) while the
  bridge runs. If the bridge could not start, the tooltip says why. The usual reason is a second ArcGIS Pro
  window: only one can hold the port, so the second one has no bridge.
- **Ping** asks the bridge the same question the assistant asks. You see the open project, how many maps and
  layouts it has, what is in front, and the add-in version. If ArcGIS Pro is busy (a long tool, an open dialog) it
  says so instead of timing out.
- **Zoom to Layer** zooms to the layer selected in the Contents pane; with nothing selected, to the first visible
  layer. Any layer type works. It runs inside ArcGIS Pro and does not use the bridge.

## Portal: Publish

**Publish** uploads layers of the **active map** to the portal you are signed in to in ArcGIS Pro, into a folder,
with a summary, description and tags derived from the data.

![Publish layers dialog: folder, the map's layers each with its own type, a web map option and a replace option](images/publish.png)

- **Folder**: the portal folder the items go to. It is created if it does not exist.
- **Layers**: tick the ones to publish (or **Select all**). Each has its own type, **Feature**, **Tile** or
  **Vector Tile**; **Set every type to…** changes them all. Two layers with the same name are told apart by
  their group and their order in the Contents pane.
- **Create a web map of these layers in the folder**: its id is then filled in for you in Create Web App and
  Create Dashboard.
- **Replace items of the same name that I already own**: off by default. When it is off, a layer whose name is
  already in your content is not published and the result says so. When it is on, a hosted feature layer of
  that name is overwritten, and edits made online to it are lost. For **Tile** and **Vector Tile** the old layer
  of the same kind, with its package, is removed only once the new one is ready to upload (a tile layer is
  staged on your machine first); a hosted feature layer, web map or app of that name is never removed, and an
  item protected against deletion stops that layer instead of being unprotected. If the upload then fails, the
  result says what had already been removed.
- The project is saved first, because the layers are published from the saved project. Unsaved **edits** are not
  published; you are asked before going on.
- The items are published **private**. Share them from the portal. A web app made from private items asks each
  visitor to sign in.

The result lists every layer with a link to its item, and says what failed and why. Tile layers are cached by the
portal, which can cost credits on ArcGIS Online.

## Web App: Create Web App

**Create Web App** generates a static site (ArcGIS Maps SDK for JavaScript 5.0 and Calcite, no build step) from
a web map or hosted layers, and opens it in your browser from this computer before you deploy it.

![Create Web App dialog: title, web map, hosted layers, basemap, tools, output folder and preview port](images/create-web-app.png)

- **App title**: shown in the app's header.
- **Web map**: the item id of a web map, or the address of its item page (the id is taken from it). After a
  Publish that created a web map it is already filled in. Or give **hosted layers** instead.
- **Basemap** and **Tools** (legend, layer list, search, basemap gallery, home button).
- **Output folder** (with **Browse…**) and **Preview port**. If the port is taken, a free one is used.
- The app reads the items from the portal ArcGIS Pro is signed in to, ArcGIS Online or your Enterprise portal.

**Create and preview** writes `index.html`, `config.js` and the script, serves the folder on `127.0.0.1` and
opens the browser. The preview runs inside ArcGIS Pro and stops when ArcGIS Pro closes.

## Web App: Create Dashboard

**Create Dashboard** builds an interactive dashboard: a map, indicators that recalculate as you move the map, a
category breakdown and a list of the features in view. Fields are read from the data in the browser, so leaving
the optional boxes empty picks sensible ones.

![Create Dashboard dialog: title, web map, hosted layers, basemap, optional category and number fields, map tools, output folder and port](images/create-dashboard.png)

- **Web map**: its first feature layer drives the indicators (or give hosted layers; the first is the main one).
- **Category field** and **Number fields** are optional.
- The rest is the same as Create Web App.

## Web App: Deploy Web App

**Deploy Web App** pushes a generated app folder to a GitHub repository and can publish it as a website with
GitHub Pages. **The repository is public**, so the button is careful about what it sends.

![Deploy Web App dialog: web app folder with the number of files, repository name, GitHub token, upload or publish as a website](images/deploy-web-app.png)

- **Web app folder**: the folder Create Web App or Create Dashboard just wrote is offered. It must be a generated
  app (it has `index.html` and `config.js`); the dialog shows how many files will be pushed and refuses a folder
  that is plainly something else.
- **Repository name**: if a repository of yours already has that name, nothing is pushed until you answer a
  question that says whether Salah MCP made it, which of its files would be replaced and, for a website, which
  branch GitHub Pages would use. Its other files are never touched.
- **GitHub personal access token**: used for this deployment only and not stored. The link opens GitHub's page
  for creating one. See [Deploy to GitHub](RIBBON.md#deploy-to-github) for the permissions.
- **Upload the files only**, or **Upload and publish as a website (GitHub Pages)**.

You confirm the file count, the size and the word *public* before anything is sent. The result gives the
repository and the website address, and says plainly when the website could not be switched on or a file was not
pushed.

## Two ways to build an app: static vs. custom

Once your data is in the portal, there are **two routes** to a finished
application — pick by how much control you want. Both reference your published
data by its **Web Map / layer item‑id**, so the app inherits the symbology,
labeling and popups you published.

### 1) Static apps (generated) — the quick path

The `webapp_create` tool (`kind=app` or `kind=dashboard`; and the **Create Web App**
/ **Create Dashboard** ribbon buttons) emit an opinionated, no‑build static site
(ArcGIS Maps SDK for JS 5.0 + Calcite + map components). Give them a **Web Map
item‑id** (or layer item‑ids) and they wire up the map, widgets, indicators and
interactions for you. Fast, consistent, zero hand‑coding.

### 2) Custom apps (built with Claude) — your design & workflow

When you want **your own design, layout, branding, workflow and concept**, skip
the generator and just **describe the app to Claude**. Claude hand‑writes a
bespoke ArcGIS Maps SDK for JS 5.0 application around your published **item‑id** —
custom Calcite panels, charts, tools and interaction logic, exactly to your spec.

**Typical flow:**

1. **Publish** your data / web map (ribbon **Publish**, or `portal_publish`
   + `portal_map action=create`) and copy the **item‑id** from your portal.
2. In Claude, describe the app and hand it the item‑id, e.g.:

   > **You:** "Build a single‑page flood‑response app. Left: a Calcite panel with
   > a date slider and a 'shelters only' filter. Center: the map from Web Map
   > item‑id `a1b2c3…`. Right: a live count of affected buildings and a bar chart
   > by district that updates with the map extent. Dark theme, our logo in the
   > header. Use ArcGIS Maps SDK for JS 5.0."

3. Claude generates the full app (and can drop the files into a folder for you).
4. Preview it locally (`python -m http.server`), then deploy with **Deploy Web
   App** / `webapp_github_pipeline`.

> The static generators are the quick path; the custom route is the creative one —
> same published data (referenced by **item‑id**), unlimited UI/UX. You can also
> start from a generated app and ask Claude to restyle or extend it.

## Deploy to GitHub

The **Deploy Web App** button (and the `webapp_github_pipeline` tool) create a
public repo, push the static files via the contents API, and optionally enable
GitHub Pages. Your token must be able to **create repos** and **write files**:

- **Classic token (simplest):** the **`repo`** scope covers everything.
- **Fine-grained token:** Repository access **All repositories**, with
  **Administration + Contents + Pages = Read and write**. A token scoped to "only
  select repositories" cannot create new repos.

Not sure what your token can do? Run the bundled checker (it never reveals your
token):

```bat
python demos\check_github_token.py --try-create
```

You want to see **✓ CREATE OK** and **✓ PUSH OK**.
