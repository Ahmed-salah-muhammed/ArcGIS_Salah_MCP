"""GitHub deploy pipeline for the generated static web app (Layer 3 helper).

Creates a public GitHub repo, pushes the static web-app files (Base64 via the
contents API), and — when ``deploy_mode`` is "live" — enables GitHub Pages for a
production URL. Used two ways:

  * the MCP tool ``webapp_github_pipeline`` (agent-driven), and
  * a stdin runner — ``python -m arcgis_pro_salah_mcp.webapp.github`` — that the
    SalahAIBridge "Deploy Web App" ribbon button shells out to (token on stdin).

``requests`` is imported lazily (it ships with arcgispro-py3), so importing this
module never fails and a missing dependency comes back as a clean error envelope.
"""
from __future__ import annotations

import base64
from pathlib import Path

from .._result import err, guard, ok
from ..config import CONFIG

GITHUB_API = "https://api.github.com"
# what a generated app is: three files and a few KB. Far more than that is the wrong folder.
MAX_FILES = 200
MAX_BYTES = 25 * 1024 * 1024
_API_VERSION = "2022-11-28"


def _requests():
    import requests  # ships with arcgispro-py3
    return requests


def _headers(token: str) -> dict:
    return {
        "Authorization": f"Bearer {token}",
        "Accept": "application/vnd.github+json",
        "X-GitHub-Api-Version": _API_VERSION,
        "User-Agent": "ArcGIS-Pro-Salah-MCP",
    }


def _collect(src: Path) -> list[tuple[str, Path]]:
    """(repo-relative POSIX path, absolute path) for every file under ``src``."""
    return [
        (p.relative_to(src).as_posix(), p)
        for p in src.rglob("*")
        if p.is_file() and ".git" not in p.parts
    ]


def _paths_in(requests, h: dict, owner: str, name: str, branch: str) -> set[str]:
    """Every file path on ``branch`` of the repository (empty when it has none or cannot be read)."""
    tree = requests.get(f"{GITHUB_API}/repos/{owner}/{name}/git/trees/{branch}", headers=h,
                        params={"recursive": "1"}, timeout=30)
    if tree.status_code != 200:
        return set()
    return {e.get("path") for e in (tree.json() or {}).get("tree") or [] if e.get("type") == "blob"}


@guard
def github_pipeline(repo_name: str, token: str, deploy_mode: str = "upload",
                    app_dir: str | None = None, overwrite: bool = False) -> dict:
    """Create a public repo, push the static web app, optionally enable Pages.

    ``deploy_mode="live"`` (or "deploy"/"pages") also turns on GitHub Pages on the repository's default branch
    and returns the production URL. A repository of that name that already exists is NOT written to unless
    ``overwrite`` is true: the answer is then ``code="repo_exists"`` with the files that would be replaced
    (it used to be reused silently, so a second app deployed under the default name replaced the first site).
    """
    if not repo_name or not token:
        return err("repo_name and token are required.")

    src = Path(app_dir or CONFIG.webapp_output_dir).resolve()
    if not src.is_dir():
        return err(f"web app folder not found: {src} (generate it first with webapp_create).")
    files = _collect(src)
    if not files:
        return err(f"no files to deploy in {src}.")
    # The repository is PUBLIC. A folder typed one level too high would publish the whole project
    # (.aprx, geodatabase, documents), so only something that looks like a generated app is pushed.
    names = {rel for rel, _ in files}
    size = sum(p.stat().st_size for _, p in files)
    missing = [f for f in ("index.html", "config.js") if f not in names]
    if missing or len(files) > MAX_FILES or size > MAX_BYTES:
        return err(
            f"{src} does not look like a generated web app ({len(files)} files, {size / 1048576:.1f} MB"
            f"{', no ' + ' or '.join(missing) if missing else ''}). Nothing was pushed: the repository is "
            f"public. Generate the app with webapp_create and deploy that folder.", code="not_a_web_app")
    live = str(deploy_mode).lower() in ("live", "deploy", "pages", "website")

    requests = _requests()          # only now: the folder is checked before anything can be sent

    h = _headers(token)

    # 1. authenticate / resolve the owner
    who = requests.get(f"{GITHUB_API}/user", headers=h, timeout=30)
    if who.status_code != 200:
        return err(f"GitHub auth failed (HTTP {who.status_code}): {who.text[:200]}")
    owner = who.json().get("login")

    # 2. create the repo (auto_init gives a default branch we can write to)
    created = requests.post(
        f"{GITHUB_API}/user/repos", headers=h, timeout=30,
        json={"name": repo_name, "private": False, "auto_init": True,
              "description": "Static ArcGIS Maps SDK for JS app — published by Salah MCP."},
    )
    reused = False
    if created.status_code == 201:
        info = created.json() or {}
    elif created.status_code == 422:            # "name already exists on this account" - or a bad name
        got = requests.get(f"{GITHUB_API}/repos/{owner}/{repo_name}", headers=h, timeout=30)
        if got.status_code != 200:
            return err(f"create repo failed (HTTP 422): {created.text[:200]}")
        info = got.json() or {}
        reused = True
        full = info.get("full_name") or f"{owner}/{repo_name}"
        if info.get("archived"):
            return err(f"The repository {full} is archived: GitHub accepts no pushes to it. Nothing was pushed.",
                       code="repo_archived", repository_url=info.get("html_url"))
        if not overwrite:
            branch = info.get("default_branch") or "main"
            present = _paths_in(requests, h, owner, info.get("name") or repo_name, branch)
            replaced = sorted(rel for rel, _ in files if rel in present)
            ours = "published by Salah MCP" in (info.get("description") or "")
            return err(
                f"The repository {full} already exists" +
                (" (an earlier Salah MCP deployment)" if ours else ", and Salah MCP did not create it") +
                f". Deploying into it replaces {len(replaced)} of its files" +
                (f" ({', '.join(replaced[:6])}{', ...' if len(replaced) > 6 else ''})" if replaced else "") +
                (f" and switches GitHub Pages on for its {branch} branch" if live else "") +
                ". Nothing was pushed. Call again with overwrite=true to deploy into it, or choose another repo_name.",
                code="repo_exists", repository_url=info.get("html_url") or f"https://github.com/{full}",
                made_by_salah_mcp=ours, private=bool(info.get("private")), default_branch=branch,
                files_replaced=replaced, files_added=len(files) - len(replaced))
    else:
        hint = ""
        if created.status_code == 403:
            hint = (" — this token can't create repositories. Use a classic token with "
                    "the 'repo' scope, OR a fine-grained token with Repository access set "
                    "to 'All repositories' and Administration + Contents + Pages = Read and "
                    "write. (Or create the repo on GitHub first, then a fine-grained token "
                    "scoped to just that repo with Contents + Pages write is enough.)")
        return err(f"create repo failed (HTTP {created.status_code}): {created.text[:200]}{hint}")

    # the name GitHub gave the repository (it rewrites some characters) and the branch it really has
    name = info.get("name") or repo_name
    branch = info.get("default_branch") or "main"
    repo_url = info.get("html_url") or f"https://github.com/{owner}/{name}"

    # 3. push each file via the contents API (update in place if it already exists)
    pushed = 0
    push_errors = []
    for rel, abspath in files:
        url = f"{GITHUB_API}/repos/{owner}/{name}/contents/{rel}"
        body = {
            "message": f"Add {rel} (Salah MCP)",
            "content": base64.b64encode(abspath.read_bytes()).decode("ascii"),
            "branch": branch,
        }
        existing = requests.get(url, headers=h, params={"ref": branch}, timeout=30)
        if existing.status_code == 200:
            body["sha"] = existing.json().get("sha")
        put = requests.put(url, headers=h, json=body, timeout=60)
        if put.status_code in (200, 201):
            pushed += 1
        else:
            push_errors.append(f"{rel}: HTTP {put.status_code} {put.text[:120]}")

    # Don't report a hollow success: if nothing landed, the repo was created but the
    # files couldn't be written — surface why (almost always a missing permission).
    if pushed == 0 and push_errors:
        hint = ""
        if any("HTTP 403" in e for e in push_errors):
            hint = (" — the token can create the repo but can't write files. Add "
                    "'Contents: Read and write' to the fine-grained token, or use a "
                    "classic token with the 'repo' scope.")
        return err(f"pushed 0/{len(files)} files. First error: {push_errors[0]}{hint}",
                   repository_url=repo_url)

    # 4. optionally enable GitHub Pages
    production_url = None
    pages_error = None
    if live:
        pg = requests.post(
            f"{GITHUB_API}/repos/{owner}/{name}/pages", headers=h, timeout=30,
            json={"source": {"branch": branch, "path": "/"}},
        )
        if pg.status_code in (201, 409):   # created / already enabled
            production_url = f"https://{owner}.github.io/{name}/"
        else:
            # a deployment "as a website" that has no website must say so, not look like a success
            pages_error = f"GitHub Pages was not enabled (HTTP {pg.status_code}): {pg.text[:160]}"

    payload = {
        "repository_url": repo_url,
        "production_url": production_url,
        "files_pushed": pushed,
        "files_total": len(files),
        "deploy_mode": deploy_mode,
        "branch": branch,
        "existing_repository": reused,
    }
    if pages_error:
        payload["pages_error"] = pages_error
    if push_errors:   # some files landed, some didn't — report the stragglers
        payload["push_errors"] = push_errors
    return ok(payload)


def _main() -> None:
    """stdin JSON runner for the C# 'Deploy Web App' button.

    Reads ``{"repo_name","token","deploy_mode","app_dir","overwrite"}`` from stdin and prints
    one ``SALAH_RESULT:<envelope-json>`` line (token never appears in argv). Add-in 0.1.9 sends
    ``overwrite: false`` and asks the user when the answer is ``repo_exists``; 0.1.8 and older send no
    ``overwrite`` and their dialog told the user that an existing repository of that name is reused, so a
    missing key keeps that behaviour.
    """
    import json
    import sys

    try:
        raw = sys.stdin.read().lstrip("\ufeff")  # tolerate a UTF-8 BOM on stdin
        payload = json.loads(raw) if raw.strip() else {}
    except Exception as exc:  # noqa: BLE001
        print("SALAH_RESULT:" + json.dumps(err(f"bad input: {exc}")), flush=True)
        return

    result = github_pipeline(
        payload.get("repo_name", ""),
        payload.get("token", ""),
        payload.get("deploy_mode", "upload"),
        payload.get("app_dir") or None,
        bool(payload.get("overwrite", True)),
    )
    print("SALAH_RESULT:" + json.dumps(result), flush=True)


if __name__ == "__main__":
    _main()
