# Plan — Documentation language rule + Docs/AGENTS organization

Final pre-flight done 2026-12-18 (working tree clean, branch `develop`). Nature: a
documentation change. By owner decision it also re-points **citations inside source**
(comments, doc-comments, spec names and one dev-only exception `detail`) — zero behavior
change. Four themed change sets, executed in order; commit each separately **only when the
owner asks** (repo rule: small themed commits). No level-of-effort estimate.

## Measured context

- `Docs/` = 48 files over numbers 00–46: 41 and 45 were never occupied (no deletions in git
  history — the holes come from parallel-branch merges); **40 ×2** (user-picker,
  user-type-ladder), **43 ×3** (on-demand-traffic-sync, history-admin-all-records,
  form-validation-feedback).
- Bare `Docs/40` / `Docs/43` citations live in docs **and code**: ≈124 × `Docs/43` in ≈50
  source files, ≈110 × `Docs/40` in ≈40, plus ≈60 / ≈57 in markdown.
- `Docs/00-index.md`: Files table stops at 39 (8 files missing: both 40s, 42, all three 43s,
  44, 46); "Read this when…" lacks 21, 26, 28, 29, 30, 31, 33 and the three files absent
  entirely; its self-description is outdated.
- `AGENTS.md` = 81.7 KB: lines 1–175 = 13.6 KB, conventions table = 28.9 KB (7 rows > 1,000
  chars hold 10.7 KB; one row > 2,000 chars at line 216; one bullet > 2,000 at line 302),
  Index = 24.0 KB, Known gaps = 15.2 KB. Three passages (lines 216, 274, 309) still state
  the superseded first-auth fallback and are kept correct only by three banners
  (178, 234, 288).
- Language reality: all 48 Docs files = Persian body + `> **English summary**`; AGENTS.md =
  English body + Persian one-liners; `Database/LocalDatabase/README.md` = English title +
  both summaries + Persian body; user docs Persian. Root `TODO.md` has 0 Latin-first
  Persian lines; `Architecture/TODO.md` has ≈20 and **≈30 open items in 7 sections**.
- All 22 `TODO.md:N` line citations are **already stale** (e.g. `TODO.md:16` in Docs/38 means
  the CoreUI item, now line 47). Every cited root item is completed except the UM follow-up.
- 25 markdown references point into `Architecture/`, plus 3 source comments
  (`UserManagerHelper.cs:15`, `RequiredSettingsGuard.cs:33`,
  `SyncUserActiveInactiveRemoveTest.cs:339`). No reference points at `Docs/temp-plan`.
- `.kilo/plans/*` pointers in docs are provenance notes to session plans (several already
  dangling by design — Docs/24 says the folder is untracked): leave untouched.

## Locked decisions (owner, 2026-12-18)

1. Language rule recorded now; **no translation pass** — conformance lands with edits.
2. Collisions fixed **fully**: picker → 47, history → 48, form-validation → 49; citations
   re-pointed in docs **and source**; empty numbers stay empty; collisions are fixed at merge.
3. `Docs/00-index.md` regenerated.
4. AGENTS.md slimmed by **moving** content; target **≤ 60 KB**; conventions table untouched
   except splitting its one > 2,000-char row.
5. Full Archive reorg: root `Archive/`; `Architecture/` moved there; its open items go to the
   live `TODO.md`; completed root-TODO items go to `Archive/todo-done.md`; `Docs/temp-plan/`
   moved, not deleted.
6. Giant-doc work in `Docs/` deferred (no splitting, restructuring or TOC).
7. Two code-structure principles recorded in the Quality bar **with the reworded text**
   (size is a symptom judged by cohesion; gradual fix at the touch point, with guardrails).
   Rule only — this change performs no refactoring.

## Change set 1 — Language rule + code-structure principles (AGENTS.md)

Insert between "Quality bar (mandatory)" and "Conventions for safe edits" (the legacy
folder is still `Architecture/` here; change set 3's sweep renames it):

```markdown
## Documentation language (mandatory)

- **Language follows the author.** Agent-authored documents — `AGENTS.md`, everything
  under `Docs/`, and the technical READMEs beside the code
  (`Database/LocalDatabase/README.md`) — are written in **English** (title and body; one
  one-line Persian summary per section/doc is the sanctioned exception for the human
  reader). User-authored documents — `TODO.md`, `IDEAS.md`, the root `README.md` and the
  legacy notes under `Architecture/` — are **Persian** and are never translated by the
  agent; anything the agent appends there (completion notes, status annotations) is
  Persian too.
- **Conformance is gradual, never a translation pass.** Text you write or rewrite goes in
  the document's target language; existing non-conforming text (a Persian body in
  `Docs/`, a Persian line that starts with a Latin word) is converted only when that
  passage is being rewritten anyway. A mixed-language file during the transition is
  expected. Historical decision records keep their `> **English summary**` blockquote as
  the agent's reading surface; a new English doc adds no summary block.
- **A Persian line starts with a Persian word.** A Latin token (`Docs/43`, `Renewal`,
  `set-prefix`, a URL) may appear *inside* the sentence, never as its first word —
  otherwise the bidi paragraph renders left-anchored and unreadable. Put the label after a
  Persian lead («اصلاح C1: …») or on its own line. Markdown list markers, checkbox states,
  and digits are neutral.
- **`Architecture/` is frozen history.** Read it for provenance only; never treat a
  checklist there as a backlog. The only live backlog is the root `TODO.md`.
- **Doc numbers are unique and permanent.** One number per file, never reused; a number
  left empty (by a deleted doc, or never used — 41 and 45) stays empty: skip over it,
  never backfill. **Numbers may collide on a branch merge** (this is how 40 and 43
  collided): before finishing a merge, run `ls Docs/` and fix any collision in the merge
  itself — the incoming doc moves to the next free number and every citation of it (docs,
  code comments, spec names) is re-pointed. The next new doc takes `max + 1`. Cite a doc
  by its number where that number is unique; a full slug
  (`Docs/43-on-demand-traffic-sync`) is always acceptable.
```

Persian one-liner right after it (the file's bilingual style):

```markdown
**قاعده‌ی زبان اسناد (الزامی)**: اسنادِ agent — «AGENTS.md»، «Docs/» و READMEهای فنی کنار کد —
انگلیسی؛ اسنادِ کاربر — «TODO.md»، «IDEAS.md»، «README.md» و یادداشت‌های legacy — فارسی و
بدون ترجمه؛ هر خط فارسی با کلمه‌ی فارسی شروع شود تا راست‌چین و خوانا بماند.
```

One row in the "Conventions for safe edits" table:

```markdown
| Write or edit any document | Follow the documentation-language rule above: agent docs (`AGENTS.md`, `Docs/`, technical READMEs) English; user docs (`TODO.md`, `IDEAS.md`, root `README.md`, `Architecture/`) Persian — never translate one into the other, new/rewritten text in the target language, and a Persian line always starts with a Persian word (Latin identifiers only inside the sentence). Doc numbers are unique and permanent — fix collisions at merge (re-pointing docs, code comments and spec names), never backfill an empty number. No line of `AGENTS.md` may exceed 2,000 characters (the Read tool truncates longer lines). |
```

**1b. Quality bar additions.** In "Quality bar (mandatory)", insert two bullets right after
the "Maintainability at minimal cost" bullet (this change records the rule only — it
performs no refactoring):

```markdown
- **Size is a symptom, not a verdict.** An oversized *production* class or file is a reason
  to ask a design question, not proof of a flaw — long test fixtures, vendored code
  (`Backend/Tik4net/`), mappers and cohesive CRUD facades are long and healthy. The question
  is cohesion: does the unit carry more than one responsibility (quoting, issuing, settling,
  gating and reporting in one class is a flaw — extract by responsibility, never by line
  count or `partial`), or one responsibility that is simply long? Judge by what changes
  together and what one change forces you to read. A method of a few hundred lines is the
  stronger smell.
- **Fix it gradually, at the touch point.** When a task enters an oversized unit, leave the
  part it touched better than it was: extract that responsibility (a gate, a helper, one
  step of a long method) into a named unit inside the same layer — never a rewrite, never a
  split by size. Behavior-preserving, so a refactor is its own themed commit with no
  functional change in it; verified by the tests you can actually run (code covered only by
  the VM tier is refactored only when that tier can run); and bounded by the task — an
  extraction bigger than the task becomes a Persian item in `TODO.md`, not a detour.
```

Append the Persian summary after the section's two existing Persian summaries:

```markdown
**دو قاعده‌ی ساختار کد (الزامی)**: حجم زیادِ یک واحدِ کدِ محصول نشانه است نه حکم — پرسشِ
انسجام مطرح می‌شود (چند مسئولیت در یک کلاس = اشکال، یک مسئولیتِ طولانی = سالم) — و اصلاح در همان
نقطه‌ی لمس و به‌مرور انجام می‌شود: استخراجِ مسئولیت، بدون تغییر رفتار، در کامیت جداگانه و در محدوده‌ی
همان تسک؛ بزرگ‌تر از آن، یک قلمِ فارسی در «TODO.md» می‌شود.
```

## Change set 2 — Resolve the collisions, re-point citations, regenerate 00-index

**2a. Renames** (the most-cited occupant keeps its number; movers take the next free
numbers in land order):

| From | To | Own title |
|---|---|---|
| `Docs/40-user-picker.md` | `Docs/47-user-picker.md` | `# 40 —` → `# 47 —` |
| `Docs/43-history-admin-all-records.md` | `Docs/48-history-admin-all-records.md` | `# ۴۳ —` → `# ۴۸ —` |
| `Docs/43-form-validation-feedback.md` | `Docs/49-form-validation-feedback.md` | `# 43 —` → `# 49 —` |

Keepers: `Docs/40-user-type-ladder.md`, `Docs/43-on-demand-traffic-sync.md`.

**2b. Scope and mechanics.** Re-point only citations of the three moved docs. Scope:
`AGENTS.md`, `Docs/*.md` (top level), `TODO.md`, `IDEAS.md`, `Architecture/TODO.md`, and
source under `Backend/`, `Frontend/src/`, `Scripts/` (`.cs`, `.ts`, `.html`, `.scss`,
`.sh`, `.mjs`). Excluded and frozen: `Docs/temp-plan/`, `.kilo/plans/`. Replace inside the
mapped files only, on comment / doc-comment / spec-name lines, plus markdown link targets
(the old filenames). Two deliberate exceptions to "comment-only": spec `describe`/`it`
names (test titles) and the dev-only `detail` literal at
`Backend/Application/Account/AccountApplication.cs:251` — never a user-facing message
(verify: the first `UserException` argument stays the Persian sentence). Quoted git commit
titles (e.g. `` `feat(frontend): shared searchable user picker (Docs/40)` `` in Docs/38 and
in the picker doc's D10) stay verbatim — add «(اکنون Docs/47)» outside the quote.
Every unmapped bare `Docs/40` means the ladder and every unmapped bare `Docs/43` means
on-demand: both stay.

**2c. Referent map.**

→ **47 (user-picker)** — docs: `AGENTS.md` (user-picker conventions row, ~line 219),
`Docs/38-coreui-ui-unification.md` line 83 (3), `Docs/43-history-admin-all-records.md`
line 24 («الگوی user-picker»), the file itself (line 148 self-list; its "Ladder context:
Docs/40." on line 22 stays). Code: `Frontend/src/app/@components/user-picker/
user-picker.component.ts` (1), `.component.scss` (1), `.component.spec.ts` (1),
`Frontend/src/scss/_material.scss` (2 — picker D5/D6), `Frontend/src/app/management/wallet/
wallet.component.ts` (1 — picker D8 «سه مصرف‌کننده»).

→ **48 (history-admin-all-records)** — docs: `TODO.md` lines 15, 18; `Docs/08-portal-api.md`
line 55; `Docs/38` line 84 (2); `Docs/18-test-coverage.md` line 62 (2) and the section
`### Docs/43 (تاریخچه…)` lines 266–272. Code (Backend): `Domain/Account/IHistoryRepository.cs`,
`Infrastructure/Repository/HistoryRepository.cs`, `Application/Account/AccountApplication.cs` (2),
`Application/Account/IAccountApplication.cs`, `Portal/Controllers/AccountController.cs`,
`Tests/Mock/MockLocalRepository/HistoryRepositoryMoq.cs`,
`Tests/Facts/LocalDatabase/HistoryRepositoryTest.cs`, `Tests/Facts/Application/AccountAppTest.cs` (4).
Code (Frontend, `app/history/`): `history.component.ts` (6), `.component.html` (4),
`.component.scss` (1), `.component.spec.ts` (3), `history.service.ts` (1).

→ **49 (form-validation-feedback)** — docs: `AGENTS.md` (mobile-validators row, ~line 194,
2), `TODO.md` line 36, `Architecture/TODO.md` line 59, `Docs/18` section
`### Docs/43 (اعتبارسنجی…)` lines 390–402. Code (Frontend only):
`app/management/users/users.component.ts` (6), `users.component.html` (1),
`users.component.spec.ts` (7), `user-detail-modal.component.ts` (8),
`user-detail-modal.component.spec.ts` (7), `app/register/register.component.ts` (3),
`.component.html` (3), `.component.spec.ts` (5), `app/@components/captcha-input/
captcha-input.component.ts` (1), `.component.html` (1), `.component.spec.ts` (1),
`app/login/login.component.html`, `app/forgot-password/forgot-password.component.html`,
`app/change-password/change-password.component.html` (1 each),
`app/@services/validators/mobile-validators.ts` (1), `validators.spec.ts` (1).
(`users.component.*` and `user-detail-modal.*` also cite `Docs/40` for the ladder — those stay.)

**2d. Regenerate `Docs/00-index.md`** in English (it is an agent doc and this is a full
rewrite; no summary block): Files table with all 48 files under their final numbers;
complete "Read this when…" (add 21, 26 — noting the Docs/40 ladder supersedes its payer
axis —, 28, 29, 30, 31, 33, 47, 48, 49); split the map into "Reference layer (00–14)" and
"Decision records (15+, chronological, unique numbers)"; replace the stale
self-description with a pointer to the language rule. The "Related legacy docs" section
still says `Architecture/` here (change set 3 renames it — links stay valid per set).

**2e. Checks.** Old filenames → 0 hits in scope. In every mapped file the old number → 0
hits. `grep -rlP 'Docs/43(?![-\w])'` over scope lists only keeper-referent files.
`ls Docs/ | grep -oP '^\d+' | sort -n | uniq -d` → empty. `dotnet build
Backend/Photon-Bypass.sln` → 0 errors. `dotnet test Backend/Tests/Tests.csproj --filter
'Prerequisite!=Vm&Prerequisite!=Mssql'`. `cd Frontend && yarn test --watch=false` and
`yarn check-theme`.

## Change set 3 — Archive/ and a single live backlog

1. Create `Archive/`.
2. **Legacy TODO stays a frozen snapshot.** Copy (do not cut) every open `[ ]` item of
   `Architecture/TODO.md` (≈30 items: release-after cleanups under item 7; amnezia; front
   design; wallet deactivation; footer check-mark; null-value handling; daily log split;
   daily log zip; repository query simplification; per-account lockout; registration
   enablement; `target` removal from application inputs; Radius local-DB access; radius-
   inactivated warning; customer server change; first-auth on renewal; `SetOVpnCertificate`;
   stale certificates; tik4net list output; OVPN throttle; receipt-amount reconciliation;
   pending-invoice expiry; slice 3; x-ui bandwidth; `openGroup`; `user-group/delete`;
   `EstimateResult` Bandwidth; `/renewals` report; `RetiredKeyWarnings`; `Role`/`UserType`
   columns; pre-broken tests) into a delimited block at the end of root `TODO.md`:
   `## منتقل‌شده از بایگانی (۲۰۲۶-۱۲-۱۸)`, the seven legacy section headings as `###`,
   original order and nesting, resolved sub-notes kept as nested context, duplicates of
   existing open items dropped. Latin-lead leads get a Persian first word («قفل شدن اکانت
   پس از چند خطا…», «در صفحه‌ی `/users` مقدار پیش‌فرض `openGroup`…»); already-Persian items
   are copied verbatim. In `Architecture/TODO.md` edit **line 3 in place** (no line added
   or removed, so `Archive/TODO.md:NN` citations keep working) to say the file is frozen
   and its open items moved to the root `TODO.md`.
3. Move `Architecture/*` → `Archive/` (filenames unchanged) and `Docs/temp-plan` →
   `Archive/temp-plan` (`git mv`, or plain `mv` — git tracks the rename either way).
   Relative links `../Docs/…` inside the moved files stay valid (same depth).
4. Root `TODO.md`: move the completed blocks (lines 15–18, 23–28, 30–47, 49) with their
   nesting and annotations, in order, to a new `Archive/todo-done.md`; promote the open
   follow-up on line 29 (UM on-demand refresh) to a top-level open item; line 48 stays.
   What remains is open items only.
5. Path sweep `Architecture/` → `Archive/`: `AGENTS.md` (repo-map row, mermaid node,
   Index pointer, ≈5 mentions, and the change-set-1 text), `Docs/00-index.md` legacy
   section, `Docs/02` line 7, `Docs/06` lines 7 and 137, `Docs/12` line 43, `Docs/14` lines
   3 and 311, `Docs/15` lines 3 and 11, `Docs/16` line 133, `Docs/18` line 465, `IDEAS.md`
   line 204, and the three source comments listed in the context.
6. Citation sweep for `TODO.md:N` (all already stale — infer the referent from the citing
   doc's topic, never from the current line): `AGENTS.md` (`TODO.md:5`, `:16`, `:28`,
   `:29`), `Docs/38` (8 × `TODO.md:16` → the CoreUI item), the history record
   (`TODO.md:5-7`), the on-demand record (`TODO.md:6`, `:8`), `Docs/44` (`TODO.md:28` →
   the on-behalf item), `Docs/49` and `Docs/18:394` (`TODO.md:29` → the form-validation
   item). Every cited item is completed → cite as
   `` `Archive/todo-done.md` — «<lead text of the item>» ``; the UM follow-up cites
   `TODO.md`. `Docs/12:43` becomes `Archive/TODO.md:64` (valid — the snapshot is frozen).
7. Checks: `grep -rn 'Architecture/'` over the whole repo (excluding `.git`, `node_modules`,
   `bin`, `obj`, `dist`, `.kilo`) → 0 hits; `grep -rnoP 'TODO\.md:\d+'` in scope → only the
   `Archive/TODO.md:64` form; `ls Archive/` = four legacy md files + the `.rsc` +
   `todo-done.md` + `temp-plan/`; root `TODO.md` holds open items only; relative links in
   the moved files resolve.

## Change set 4 — AGENTS.md slimmed by moving

Keep a scratch checklist: every removed clause gets a destination row before it is deleted.

- **Index rows**: trim each to one sentence + status (implemented date / open pointer).
  The dropped detail must exist in the doc's own English summary or in the 00-index
  one-liner; where it does not, add it there first.
- **Known gaps**: keep the intro and one-line pointers to Docs/12; move detail that
  Docs/12 lacks **into** Docs/12 (new text in English — Docs/12's body is Persian today;
  a mixed file is expected under the gradual rule).
- **A clause that states a rule (never/always) belongs in the conventions table or the
  decision record** — never only in a state doc.
- **Banners go only after their superseded passages are corrected in place.** The
  first-auth fallback: rewrite the row at line 216 to the Docs/39 D13 rule (earliest
  persisted post-purchase session, or the router end-time of the matching renewal
  assignment — never the latest session or `PlanState.LastConnectTime`); lines 274 and 309
  disappear with the trim. Then drop the banners at 178, 234 and 288.
- **Line length**: split the first-auth row (line 216, > 2,000 chars) into two rows by
  concern (build/sell a first-auth plan; read back a first-auth activation) — split, do
  not trim. The line-302 bullet leaves with the Known-gaps move.
- **Keep as-is**: repo map (with the `Archive/` row), stack, build/run,
  architecture-in-60-seconds, quality bar, the language section, the conventions table,
  compact known-gap pointers.
- Target: `wc -c AGENTS.md` ≤ 60,000 and `grep -c '.\{2001\}' AGENTS.md` → 0.

## Final validation

- No duplicate doc numbers; every bare `Docs/NN` in scope resolves to exactly one file;
  old filenames → 0 hits; no remaining `Docs/43`/`Docs/40` outside keeper-referent files.
- Every relative `](…)md` link in `AGENTS.md` and `Docs/00-index.md` resolves.
- `grep -rn 'Architecture/'` → 0 hits; no stale `TODO.md:N` form; `ls Archive/` and root
  `TODO.md` as specified.
- `wc -c AGENTS.md` ≤ 60,000; no AGENTS.md line > 2,000 chars.
- The Quality bar carries the two code-structure bullets and their Persian summary line;
  the two lines stay under 2,000 characters.
- `dotnet build Backend/Photon-Bypass.sln`, the filtered backend test run, `yarn test
  --watch=false`, `yarn check-theme` — all green (source edits are comments, spec titles
  and one dev-only `detail` literal; any test failure is a defect of this change, not a
  pre-existing one to accept silently — investigate before landing).
- Spot-check ten re-pointed citations by opening the cited doc and confirming the quoted
  decision (e.g. `Docs/49 D7` in `register.component.html`, `Docs/48 D5` in
  `history.service.ts`, `Docs/47 D8` in `wallet.component.ts`).

## Risks

- A missed or mis-classed citation points at the wrong doc silently — the per-file map and
  the two greps above are the guard; when unsure write the slug form.
- Source files are touched in a docs change: keep edits to the mapped lines, run the build
  and tests, and land set 2 as its own commit so the review is a pure citation diff.
- Root `TODO.md` line numbers change — all line citations are rewritten in the same set.
- `Docs/00-index.md` is touched by sets 2 and 3 (legacy section) — sequential, links valid
  after each set.

## Out of scope (explicit)

- Giant-doc work in `Docs/` — deferred by owner decision; the evidence for later: the agent
  win is targeted reading (`grep -n '^## '` + Read offset/limit ≈ 1–3K tokens vs ~12K for a
  capped naive read), the real hazard is shape not size (16 over-long lines hold ~74 KB and
  the Read tool shows at most 2,000 chars of each), and a split must re-point 158
  `Docs/NN §X` citations.
- No translation of existing Persian bodies or Latin-first Persian lines (gradual, at the
  next edit of that passage).
- No refactoring of production code in this change — the structure rule is recorded only.
  First candidate for a later task that touches it: `Backend/Application/Plan/
  PlanApplication.cs` (1,383 lines, 19 injected dependencies, at least five
  responsibilities, `RenewalCore` 284 lines).
- `.kilo/plans/*` pointers, `Archive/temp-plan/` content, and the `peyment-P2.md` filename
  typo stay as they are.
