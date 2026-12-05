# Phase 2 — Server/realm modal forms → canonical CoreUI field pattern (Docs/38)

Phase 2 of `Docs/38-coreui-ui-unification.md` (D1 pattern C). Goal: migrate every labeled input-group in `servers.component.html` to the canonical admin-modal pattern — `label.form-label` above + `cFormControl` + grid `row g-3` — mirroring the existing exemplars (`user-detail-modal.component.html:24-79`, `plans.component.html:76`). Behavior stays byte-identical: same ngModel bindings, same i18n keys, same conditional fields.

## Scope

**In (3 modals of `Frontend/src/app/management/servers/servers.component.html`):**
1. Server create/edit modal (`.server-form`, lines ~200–308): 8 label-prepend input-groups → pattern C. Fields: name, ip, domain, realm select, capacity (number + hint), max-clients (conditional), os select, features checkbox row, transport chips block.
2. Realm create/edit modal (lines ~371–427): name, title, active, capacity-mode select, manual GB (conditional) → pattern C. The Docs/38 phase-2 row already includes this modal (realm modal is pattern A too).
3. Config modal (lines ~312–368): textarea line 336 uses raw `class="form-control"` → directive `cFormControl`; the transport select's label-prepend input-group (lines 326–333) → pattern C, so zero pattern-A fields remain in the file.

**Out:** toolbar/table/badges (phase 7/8), hints stay `small.text-body-secondary` (c-callout is phase 4), checkboxes stay `form-check` (form-switch is phase 5), no new validation/`cForm` wrapper (pattern C's feedback room is unused in this phase), test-connection modal (no form fields), `users/wallet/receipts/renewals` (phase 3).

## Resolved decisions (ambiguities — decided, not to re-litigate)

| # | Decision | Evidence |
|---|---|---|
| 1 | Behavior-identical migration: `[(ngModel)]` + `[ngModelOptions]` untouched; no `cForm`, no `c-form-feedback`, no new i18n keys (labels reuse the existing column keys) | Docs/38 D1 phase scope; spec asserts behavior, not structure |
| 2 | Realm modal migrates in this phase | Docs/38 phase-2 row note; `servers.component.html:379-416` is pattern A |
| 3 | Config-modal transport select migrates too (uniform file); spec's `select.length === 2` is scoped to `c-modal.server-form` so it stays green | `servers.component.spec.ts:122,374` |
| 4 | Grid via plain `div.row g-3` + `div.col-*` classes (like user-detail-modal), NOT `c-row`/`c-col` components — no new component imports | exemplar `user-detail-modal.component.html:22-23` |
| 5 | Selects keep `cFormControl` (not `cSelect`) as today | current `servers.component.html:225,249`, `plans.component.html:87` |
| 6 | Keep per-field classes: `ltr` (ip/domain/textarea), `digits` (capacity numbers), `placeholder` values, feature ids `feature{flag}` | spec depends on `input[id^="feature"]` |
| 7 | Hints stay `small.text-body-secondary` immediately under their field, inside the field's column | spec scroll test `servers.component.spec.ts:188-192` reads the last hint |

## Concrete layout

**Server modal** (inside `c-modal-body`): `div.row g-3` →
- `col-md-6`: name | ip (ltr)
- `col-md-6`: domain (ltr) | realm select
- `col-md-6`: capacity + hint | max-clients `@if (is_xui)` (when absent, capacity col just sits alone — no special handling)
- `col-12`: os select
- `col-12`: features — `label.form-label` above the existing `form-check` wrap (ids/`cFormCheckInput`/`cFormCheckLabel` untouched)
- `col-12`: existing transport chips block + `small` hints (create/edit variants, unchanged markup)
Footer untouched.

**Realm modal**: `col-md-6`: name | title (+hint under title) → `col-12`: active checkbox (+hint) → `col-md-6`: capacity-mode (+hint under) | manual GB `@if (manual)`.

**Config modal**: transport = `label.form-label` + `select cFormControl`; textarea = `cFormControl` (drop raw `form-control` class, keep `ltr w-100 mb-3` + `rows="12"`).

## Steps

1. `servers.component.html` — server modal restructure per layout above; move each `small` hint under its field; nothing else moves.
2. Same file — realm modal + config-modal fixes.
3. `servers.component.ts` — imports: remove `InputGroupComponent` + `InputGroupTextDirective` (none remain), add `FormLabelDirective`; nothing else.
4. `servers.component.spec.ts` — expected impact: none of the element-type/textContent/behavior assertions change (verified: queries are `textarea`, `input[type=file]`, `select` count scoped to `.server-form`, `input[id^="feature"]`, `small.text-body-secondary`, `c-badge.*`, `textContent`). Only the short-window scroll test (`spec:154-193`) is layout-sensitive — if it reddens, check that the modal keeps `[scrollable]` and that fields/hints are normal block elements (no fixed heights introduced).
5. Optional small spec addition (recommended): one assertion per migrated modal that the label sits above its input — e.g. in the create-form test, `modal.querySelectorAll('label.form-label').length` ≥ 5 and first label's rect top < its input's rect top. Keep it minimal.
6. Validation: `cd Frontend && yarn test --watch=false --browsers=FirefoxHeadless` — full suite green (Firefox per Docs/18); specifically the servers suite. Visual check light+dark of both modals (narrow window → single column).
7. Report per Docs/38 D9: fill the phase-2 row of Docs/38 §5 (date, commits, deviations, tests) and, in the same PR, tidy the phase-2 row's awkward parenthetical («مودال edit + realm-modal می‌ماند؟ نه — …») into a plain sentence stating both modals migrate.

## Commits (2, themed)

1. `feat(servers): migrate the server + config modal forms to the canonical field pattern`
2. `feat(servers): migrate the realm modal form; record phase 2 in Docs/38` (includes the §5 row + wording tidy)

## Risks / watch-points

- The scroll test is the only layout-sensitive assertion — see step 4.
- `col-md-6` collapses to full width under 768px (Karma viewport) — expected, tests tolerate it.
- Do not "improve" anything en route (no callouts, no switches, no validation) — later phases own those; mixing them would blur review and the §5 report.
- **Concurrent phase 1 (same worktree, verified 2026-12-05):** phase 1 edits only `renewal.component.html/ts/spec` — zero file overlap with phase 2. Two coordination rules:
  1. **Docs/38 writes:** phase 1 fills the §5 phase-1 row. Write phase 2's §5 row (and the §4 wording tidy) in one short edit immediately before phase 2's own commit, re-reading the file at that moment so phase 1's row rides along untouched; never hold a stale copy of the doc across an edit.
  2. **Test runs:** phase 1's in-flight spec edits may be red mid-work. Validate phase 2 with the servers suite only (`yarn test --watch=false --browsers=FirefoxHeadless --include='**/servers/**'`); run the full suite once at the end when phase 1's files are settled (committed or confirmed green).
