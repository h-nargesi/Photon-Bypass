# Docs/24 — Byte-Based Server Capacity & Customer-Facing Realm Title Decision Record

> Status: **implemented** (schema, backend, frontend, tests). Decisions D1–D8 (D8 added 2026-12-01 by IDEAS 5).
> Source plan: local planning session (the plan file lives in the untracked `.kilo/plans/` folder and is not committed).
> Persian summary: تغییرنام `Server.BandWidth` به `Server.CapacityBytes` (واحد بایت؛ فقط فرم ادمین گیگابایت می‌گیرد و تبدیل می‌کند) + افزودن `Realm.Title` به‌عنوان متن نمایشی سرور برای مشتری؛ `Realm.Name` شناسه‌ی سیستمی می‌ماند. **D8 (IDEAS 5)**: قاعده‌ی واحد — فرم‌های ورودی GB ثابت، هر لیست/tooltip/گزارش بزرگ‌ترین واحد متناسب از یک formatter (`printTraffic`/`printCapacity`)، بایت روی wire.

---

## 1. Problem

Two naming gaps surfaced while the first real servers were being registered:

1. **Capacity was named like a bit-rate.** `Server.BandWidth` held the 30-day
   sellable traffic in **bytes** (the "GB" of the purchase UI is 1024³ bytes).
   The admin form showed the raw byte integer next to a «پهنای باند» label, so
   the natural operator input (`200`, meaning 200 GB) stored 200 **bytes** and
   the realm was closed with no visible cause. The unit was stated nowhere.
2. **Customers saw the system identifier.** The realm dropdown
   («سرور (realm):»), the header account switcher and the OpenVPN
   `FRIENDLY_NAME` rendered `Realm.Name` — a ≤ 15-character identifier that was
   never written for customers.

## 2. Decisions

| # | Decision |
|---|---|
| D1 | `Server.BandWidth` is renamed to **`Server.CapacityBytes`** (`BIGINT NOT NULL`). The meaning is unchanged: the 30-day sellable traffic, in bytes. Realm capacity = Σ `CapacityBytes` over the realm's active NAS servers; `Realm.CapacityOverrideBytes` still replaces it. Fresh-install schema only — nothing has shipped, so there is no migration. |
| D2 | **Bytes are the only unit** on the wire, in the database and in the backend validation. The backend never converts. |
| D3 | **Only the admin form converts.** The input is in binary gigabytes (1024³ — the same "GB" the purchase UI sells). It is pre-filled with the exact `bytes / 1024³` (no rounding, so saving an unrelated edit cannot change the stored bytes) and sent back as `Math.round(gb × 1024³)` (exact below 2⁵³). The list column prints a formatted value (B/KB/MB/GB/TB) and never the raw integer. |
| D4 | **Upper bound: 1 PiB per server** (`ServerCrudApplication.MaxServerCapacityBytes`). Since the form takes GB, a unit mistake must not pass: `< 1` → «ظرفیت ترافیک سرور نامعتبر است!», `> 1 PiB` → «ظرفیت ترافیک سرور بیش از حد بزرگ است!». |
| D5 | **`Realm.Title NVARCHAR(50) NULL`** is the customer-facing text. `Realm.Name` stays the ≤ 15-char system identifier. `RealmEntity.DisplayTitle` = trimmed `Title`, else `Name` — an untitled realm behaves exactly as before. |
| D6 | **Only `DisplayTitle` reaches customers**: `RealmChoiceModel.Title` (`GET /api/plan/realms`) and `UserVpnAccountModel.RealmTitle` / `VpnAccountSummaryModel.RealmTitle` (login answer, `GET /api/account/get-user`, `GET /api/vpn/accounts`). `Name` stays on the wire next to it for diagnostics. Admin views keep `Name` (§4). |
| D7 | **The OpenVPN `setenv FRIENDLY_NAME` takes `DisplayTitle`** ("All" when there is no realm) and is sanitized **where the config text is written** (`ServerManagementService.SetDomain`): `Title` is free text, so quotes, backslashes and control characters are dropped — a quote or backslash would end the string early, a control character would start a new directive. |
| D8 | **Unit rule (IDEAS 5 D4, 2026-12-01; may change later).** Input forms use a **fixed GB unit** (renewal form, server capacity form — D3); every **list, tooltip and report prints the largest fitting unit** through one formatter — `printCapacity` for server capacity, its traffic twin `printTraffic` for account traffic (same 1024 ladder B/KB/MB/GB/TB, fa-IR digits, ≤ 1 fraction digit). Bytes stay the only wire/database unit (D2). The users list tooltip and the user card go through `accountSummary`, which calls `printTraffic` and nothing else — raw bytes are never printed. |
| D9 | **Demand of an unlimited-connection plan (2026-12-02, idea-1 review).** `ServerManagementService.GetPlanDemand` takes `min(quota bound, rate bound)`; the rate bound `Mbps × 125,000 B/s × window × connections` exists only when **both** the bandwidth limit and the connection count are set. `NULL` connections (Docs/29) puts no ceiling on the rate, so the quota — or `UnmeteredPlanDemandGigabytes` when there is no quota — decides. Before, `SimultaneousUser ?? 1` counted such a plan as one connection (about 2.36 TiB per 8 Mbps in a 30-day window). Chosen by the owner over keeping `?? 1` and over a configurable assumed count. The website plan sets no bandwidth and is unaffected. |

## 3. Implementation notes

- **Fresh-install schema.** The column rename and `Title` live inside the
  `CREATE TABLE` scripts; every test database is rebuilt from
  `Database/LocalDatabase/*.sql`. A pre-existing dev `FastBypass` database must
  be dropped and recreated — the `IF OBJECT_ID(...) IS NULL` guards skip an
  existing table and would leave the old column in place.
- **Raw-SQL `Server.Config` JSON keys are case-sensitive.** `ServerEntity.Config`
  parses with default `System.Text.Json` options, so keys must be PascalCase
  (`SshConfig`, `WebApiConfig`, `Ssl`, `HostName`, …). A camelCase key is
  silently ignored and the default stays (e.g. `"ssl": true` still sends plain
  requests to the API-SSL port). camelCase only works through the admin API,
  whose model binding is case-insensitive ([Docs/09](09-database.md)).
- **One realm lookup.** The three identical private `LoadRealmNames` copies
  (`AuthApplication`, `AccountApplication`, `VpnApplication`) became a single
  extension, `IRealmRepository.LoadRealms(ids)` (an empty id set answers with an
  empty dictionary instead of querying). `IRealmRepository.GetName` had one
  production caller left and was removed with it.
- **Admin views are deliberately unchanged**: `ServerRowModel.Realm`,
  `UserAccountOverviewModel`/`UserAccountRowModel.RealmName`, the capacity
  alarms and `RealmCapacityModel.Name` all keep `Realm.Name`.

## 4. Display matrix

| Surface | Shows | Since |
|---|---|---|
| Renewal realm dropdown (first purchase, stale re-pick) | `RealmChoice.Title` | D6 — label «سرور:» (was «سرور (realm):») |
| Header account switcher | `UserVpnAccount.RealmTitle` | D6 |
| OpenVPN `setenv FRIENDLY_NAME` | `Realm.DisplayTitle`, sanitized | D7 |
| Admin servers list / form | `CapacityBytes` — formatted in the list, GB in the form | D3 |
| Admin server list, column `Realm` | `Realm.Name` | unchanged (system identifier) |
| Admin users list (`(realm)` next to each account) | `Realm.Name` | unchanged |
| Admin users list, account tooltip (`UserAccountRowComponent`) + user card (`UserDetailModalComponent`) | `accountSummary(account)`: «بدون پلن» until the first purchase, else expiry / days / traffic left / traffic limit / traffic used / simultaneous users / rate limit / last connect / created — traffic in the largest fitting unit via `printTraffic` | D8 (IDEAS 5) |
| Capacity alarms, logs | `Realm.Name` | unchanged |
| `RealmCapacityModel` | `Name` + `Title` (feeds `GetRealms`) | D6 |

## 5. Open items found while registering the first servers

None of these is blocking the rename; each needs a decision before the related
server goes live in the panel.

1. **Loopback-only panels.** The panel's x-ui hosts expose the panel on
   loopback only (sshd is the only public surface). Before Docs/25,
   `XuiApiService` spoke plain HTTP(S) to `WebApiConfig.HostName` and
   `SshHandler` was password-only (`SshConfig.Port/Username/Password`) with no
   key authentication or tunnel — such a panel was unreachable as-is.
   **Decided 2026-11-26:** an SSH local port-forward per server with key
   authentication and a pinned host key; the full specification (config,
   session pool, validation, connection test, server-side prerequisites,
   rollout) is [Docs/25](25-server-channel.md) — **closed in code on
   2026-11-26**: a row with `Config.Transport = "SshTunnel"` reaches its panel
   through the pooled SSH session (`Backend/ServerBridge/Tunnel/`); rows
    without `Transport` keep the direct path. Under Docs/25 the VM-tier
    integration tests passed on 2026-11-27 and the first publish (2026-11-29)
    answered the host checks, which were then removed (Docs/25 D12); still
    open is the idle-hour worker-lifetime observation (Docs/19 §4).
2. **Link builder gaps.** **Closed in code (2026-11-27) for the deployed
   shape:** `VlessLinkService` accepts `tcp/ws/grpc/xhttp` + `none/tls/reality`
   and resolves the REALITY link fields from the flat keys of client-style
   configs (`realitySettings.serverName/fingerprint/publicKey/shortId`) first
   and then from the panel's own shape — `publicKey`/`fingerprint` under
   `realitySettings.settings`, the SNI from there or the first `serverNames`
   entry, `sid` from the first non-empty `shortIds` entry; `xhttp` carries
   `path`/`host` from `xhttpSettings` and `mode` only when it is not the
   client default `auto`. A REALITY inbound without a public key now fails
   loud instead of yielding a link no client can use. **Still open:** the
   link address is the server row's `DomainName`/`IpAddress` plus the inbound
   port (Docs/16 D4); the inbound's `externalProxy` is not read, so a realm
   whose user-facing address or port differs from the server row needs either
   the server row's `DomainName` set accordingly or a decision to honour
   `externalProxy`. OpenVPN remains gated (`SetOVpnCertificate` is
   `NotImplementedException`).
3. **User Manager credential import.** The OpenVPN server's User Manager users
   exist only on the router. Importing them into the panel needs a policy on
   passwords (they are visible only through `print show-sensitive`; storing or
   rotating them is a decision) and on the quota/expiry mapping. **Closed
   (2026-11-30, confirmed by the owner):** the existing customers were brought
   into the panel with the first release; the password and quota/expiry
   questions above were settled during that move and are not recorded here.
4. **x-ui first poll.** The first x-ui poll with `LastSeenCounter` NULL charges
   the whole panel counter (`XuiTrafficAccounting.Compute`). Imported customers
   need a per-account counter baseline before the collector sees them. **Closed
   for the first release (2026-11-30, confirmed by the owner):** the existing
   customers were brought into the panel with it. The code behaviour is
   unchanged — a later import still needs the per-account baseline.
5. **Sweep safety on import.** Until 2026-11-28 `DeactivateInvalidRadiusUsers`
   ran in the hourly `JobInterval` once at least one plan row existed and
   disabled every enabled, pattern-matching client of the managed inbound that
   was not an Active panel account — on every server registered as an active
   Radius — so helper/probe clients whose email matched the panel username
   pattern were swept as well, with no log line. **Closed in code
   (2026-11-28):** ownership is now a `PlanState` row
   ([Docs/17](17-xui-traffic.md) D17). The sweep disables only usernames that
   have one (`Suspended`, `Deactivated`, or an `Active` account left on another
   realm), on x-ui and User Manager alike, so a server can be activated before
   its customers exist in the panel's DB and its unknown clients are left
   alone. What remains is a **name collision**: a client created outside the
   panel is taken over the moment a panel account is registered under its name
   (`SyncUserAndActive`, existing behaviour — no code guard). For your own or
   probe clients on the managed inbound use an email containing a dot (for
   example `ops.probe` — a dot cannot occur in a VPN username, Docs/22 D3) or
   keep them on a separate inbound (Photon only reads `WebApiConfig.InboundId`).
6. **Mikrotik OVPN certificate names.** `LMTCA` and `CLIENT-TEMPLATE` are
   hardcoded in `MikrotikDirectService`; another CA or template on a new OVPN
   server needs them configurable.
7. **Realm editor.** Closed: admin create/update on `/servers` (`GET/POST /api/realm/*`)
   writes `Name`, `Title`, `IsActive` and `CapacityOverrideBytes`. The server form
   picks a realm from that list. `LastTrafficSync` stays untouched.
8. **Raw-SQL `Config` is case-sensitive and silently lossy.** `ServerEntity.Config`
   parses with default `System.Text.Json` options: a camelCase key (`"ssl": true`)
   is ignored without an error and the default stays — plain requests to the
   API-SSL port. Until the parser rejects unknown keys (or accepts camelCase),
   raw-SQL seeds must use PascalCase keys (§3).

## 6. Traceability

- Plan: local planning session (untracked `.kilo/plans/` file).
- Tests: [Docs/18-test-coverage.md](18-test-coverage.md) §4 table «Docs/24», plus the updated capacity, OVPN-certificate, server-CRUD and frontend rows.
- Living docs updated in the same change: [Docs/00](00-index.md), [Docs/03](03-domain.md), [Docs/08](08-portal-api.md), [Docs/09](09-database.md), [Docs/11](11-business-flows.md) §2/§4/§6, [Docs/22](22-panel-user-vpn-split.md) D4, `AGENTS.md`. Historical records (Docs/16, 17, 20) keep their wording; the old column name is stated once, in D1.
