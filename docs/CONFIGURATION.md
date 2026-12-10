# Configuration

[← Back to the README](../README.md)

## Sign-in to ArcGIS Online / Enterprise

**Nothing to set up if you are signed in to ArcGIS Pro.** Every `portal_*` tool signs in by itself, in this
order:

1. **ArcGIS Pro's sign-in** (`GIS("pro")`) — whatever portal Pro uses, ArcGIS Online or Enterprise, SSO/SAML
   included. Measured: 1.0 s. At server start it happens in the background, so the first portal call is instant.
2. A stored **profile** (`ARCGIS_PROFILE`, or `portal_connect(source="profile", profile=...)`) — credentials
   live in the OS keyring. Create one once from any Python with `arcgis`:
   `GIS("https://www.arcgis.com", username="you", password="…", profile="agol")`.
3. `url` + `username` + `password_env` — the **name** of an environment variable holding the password. A
   password is never a tool argument.
4. `api_key_env`, then anonymous (public content only).

`portal_connect(action="whoami")` shows who you are, your role and user type, and what the account can do
(`can.publish_features`, `can.share_public`, `can.manage_users`, …). Named connections
(`portal_connect(name="target", ...)`, then `connection="target"` on any tool) let content move between orgs.
The ribbon's **Publish** button uses the same Pro sign-in.

## Which Python runs the server

The server needs ArcGIS Pro's `arcgispro-py3` interpreter. If it is started with another Python, it looks for
`arcgispro-py3` (the `CLI_ANYTHING_ARCGIS_PYTHON` variable, then the usual install paths, then the registry) and
restarts itself there; `ARCGIS_SALAH_NO_REEXEC=1` turns that off.

## Environment variables

Set them in the `env` block of your MCP client's server entry, or in the system environment.

| Variable | Default | Purpose |
| --- | --- | --- |
| `ARCGIS_PORTAL_URL` | `https://www.arcgis.com` | Portal target (AGOL or Enterprise) |
| `ARCGIS_PROFILE` | — | Stored ArcGIS API for Python profile (used when Pro is not signed in) |
| `ARCGIS_JS_SDK_VERSION` | `5.0` | Maps SDK for JS version pinned in generated apps |
| `ARCGIS_WEBAPP_OUT` | `webapp-build` | Default output folder for generated apps |
| `ARCGIS_BRIDGE_PORT` | `2026` | Live bridge loopback port (no token) |
| `ARCGIS_BRIDGE_READONLY` | `false` | Truthy ⇒ `live_*` refuses commands that change the session |
| `CLI_ANYTHING_ARCGIS_PYTHON` / `ARCGIS_PRO_PYTHON` | — | Explicit path to `arcgispro-py3` python.exe |
| `ARCGIS_SALAH_TOOLSETS` | all | Comma list of tool groups to keep (see [Performance](PERFORMANCE.md)) |
| `ARCGIS_SALAH_CACHE_TTL` | `300` | Schema-cache TTL in seconds; `0` disables caching |
| `ARCGIS_SALAH_NO_WARMUP` | `0` | Truthy skips the background arcpy import |
| `ARCGIS_SALAH_NO_REEXEC` | `0` | Truthy skips the `arcgispro-py3` re-exec |
| `ARCGIS_EGDB_AUTHORIZATION_FILE` | — | Your own keycodes file for `pro_egdb_setup` (create / enable) |
| `ARCGIS_SALAH_AUDIT_LOG` | `%LOCALAPPDATA%\arcgis_pro_salah_mcp\audit.jsonl` | Audit log of every portal write (`off` disables) |
| `ARCGIS_SALAH_MAX_EDITS` | `5000` | Feature edits per `portal_layer_edit` call |
| `ARCGIS_SALAH_MAX_USERS` | `200` | Rows per `portal_onboard` run |
| `ARCGIS_SALAH_CREDIT_LIMIT` | `100` | Most credits one confirmed call may spend |
| `ARCGIS_SALAH_ALLOW_PORTAL_WRITE_EXEC` | `true` | `false` disables `portal_python mode=write` |
| `ARCGIS_SALAH_REST_HOSTS` | — | Extra hosts `portal_rest` may call |
| `ARCGIS_SALAH_NO_PORTAL_WARMUP` | `0` | Truthy skips the background arcgis import and Pro sign-in |
| `ARCGIS_SALAH_CACHE_DIR` | `%LOCALAPPDATA%\arcgis_pro_salah_mcp` | Where the arcgis API index is cached |
