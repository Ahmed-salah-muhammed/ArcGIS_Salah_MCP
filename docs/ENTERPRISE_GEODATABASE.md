# Enterprise geodatabase tools (`egdb` toolset)

[← Back to the README](../README.md)

8 tools (each with an `action`) for the whole life of an enterprise geodatabase on **SQL Server, PostgreSQL and Oracle**:
create it, connect to it from Pro, manage users and privileges, version, archive, replicate, and
keep it healthy.

| Stage | Tool (`action`) | What you can ask for |
| --- | --- | --- |
| Create | `pro_egdb_setup` (create / enable / prepare_cloud / upgrade) | *"Create an enterprise geodatabase called GIS on my SQL Server"*, *"enable a geodatabase in this Azure SQL / RDS PostgreSQL database"* (prepare_cloud returns Esri's required SQL and can run it), *"can it be upgraded?"* |
| Connect | `pro_egdb_connection` (create / describe), `live_add_to_project` | A `.sde` file, added to the open project's **Databases**; pinned to a version, a historical marker, a moment in time, or a branch connection. |
| Users & privileges | `pro_egdb_principals` (create_user / create_role / drop_user / drop_role / set_password), `pro_egdb_privileges` | Create users/roles; give view (SELECT) or edit privileges; or grant SELECT / INSERT / UPDATE / DELETE **one by one** on simple tables (`grant` / `revoke` lists); change a password; drop a user or role. |
| Prepare data | `pro_egdb_dataset` (prepare / register_versioned / unregister_versioned / archiving) | Register with the geodatabase, Global IDs, editor tracking, attachments; traditional or branch versioning; feature history on/off. |
| Versioning | `pro_egdb_versions` (list / create / alter / delete / reconcile_post / health) | Traditional versioning end to end; diagnose/repair version tables. |
| Administration | `pro_egdb_admin` (connected_users / disconnect / accept_connections / block_connections / maintenance / create_view / config_keywords) | Who is connected, kick sessions, block connections before maintenance, compress/analyze/rebuild, database views, storage keywords. |
| Replication | `pro_egdb_replica` (create / list / synchronize / export_changes / import_message / export_acknowledgement / unregister / schema_export / schema_compare / schema_import) | One-way / two-way / check-out replicas, connected and disconnected (message-file) sync, keeping replica schemas in step. |

**Bring your own license and passwords.** Nothing license-related ships with the code. Pass your own
ArcGIS Server/Enterprise keycodes file as `authorization_file`, or set it once in the MCP server's
environment. Passwords are never typed into the chat: tools take the *name* of an environment
variable. For Claude Desktop, put both in the server entry's `env` block:

```json
"env": {
  "ARCGIS_EGDB_AUTHORIZATION_FILE": "C:\\path\\to\\your\\keycodes",
  "EGDB_SDE_PWD": "...",
  "EGDB_DBA_PWD": "..."
}
```

With SQL Server and Windows authentication (`account_authentication="OPERATING_SYSTEM_AUTH"`,
`schema_type="DBO_SCHEMA"`) no password is needed at all.

**Irreversible or disruptive operations need `confirm=True`** (they refuse with `confirm_required`
first): deleting versions or replicas, unregistering versioned data, blocking or ending connections,
upgrading, repairing version tables, dropping users/roles, reconcile with `delete_versions`.

**What was verified** (ArcGIS Pro 3.7). On SQL Server Express, in throwaway geodatabases that
`pro_egdb_setup action=create` itself created and that were dropped afterwards: every tool above ran, including a
real edit in a child version reconciled and posted into its parent, one-way replication with connected
and disconnected sync, replica-schema export/compare/import, a point-in-time connection returning the
older rows, branch registration, enabling a plain database, granular grants checked in
`sys.database_permissions`, and a password change proven by logging in with the new password. On
PostgreSQL (throwaway objects in an existing geodatabase, removed afterwards): users, roles, password
change, granular grants checked in `information_schema`, views, upgrade check, version diagnosis.
Oracle, cloud services and creating a PostgreSQL geodatabase were **not** run here; the cloud SQL was
checked for syntax only (SQL Server `SET PARSEONLY`, PostgreSQL inside a rolled-back transaction).

**Things testing uncovered, which the tools now handle:**

- `ReconcileVersions` matches version names **case-sensitively** and silently skips a mismatch
  (`dbo.child` vs the stored `DBO.child`) while still "succeeding". Names are resolved to their stored
  spelling, and the result says `reconciled` / `posted` from the log, not from the tool's status.
- The DEFAULT version is `dbo.DEFAULT` in a DBO-schema SQL Server geodatabase; it is looked up.
- Enabling a SQL Server database needs `READ_COMMITTED_SNAPSHOT`; if other connections block it, the
  error carries the exact `ALTER DATABASE` statement for a DBA.
- On a point-in-time connection, **`GetCount` ignores the moment** (returns today's count) while a
  cursor returns the historical rows; and the moment is read as **UTC** for non-versioned archives but
  as **server-local time** for traditional-versioned ones.
- `UpgradeGDB` *fails* on a current geodatabase (`ERROR 001046`); `pro_egdb_setup action=upgrade` reports
  `up_to_date` instead.
- A SQL Server login that still has sessions cannot be dropped, and those sessions may be pooled
  connections that `connected_users` never shows. `ArcSDESQLExecute` cannot end them (it wraps every
  statement in a transaction and `KILL` is not allowed there), so the tool refuses before dropping
  anything and returns the `KILL` statements for a DBA.
- PostgreSQL refuses to drop a role that still holds privileges (Create Database User grants some on
  PostGIS objects); after proving the role owns nothing, `DROP OWNED BY` revokes them first.
- Branch registration adds `GDB_BRANCH_ID`, `GDB_FROM_DATE`, … to the table, but `arcpy.ListFields`
  hides them.

**Not covered:** updating an expired geodatabase license (deliberately left out), editing and
reconciling branch versions (that needs a feature service from ArcGIS Enterprise; the version tools
accept a feature-service URL but it was not tested), historical markers (Pro creates them in its
Geodatabase Connection Properties), and database-level backup/restore.
