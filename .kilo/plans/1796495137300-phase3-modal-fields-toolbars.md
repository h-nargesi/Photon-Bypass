# Phase 3 — the remaining label-prepend fields + the toolbar pattern (Docs/38)

Phase 3 of `Docs/38-coreui-ui-unification.md` (D1 + D6). Goal: every remaining pattern-A field (a Persian label as an input-group prepend) migrates to the canonical pattern-C (`cLabel` above + `cFormControl`/`cSelect`), the renewals toolbar takes the canonical search/filter shape, the wallet adjust row becomes a pattern-C grid, and the **inert `select cFormControl` attribute is swept to the real `cSelect` directive** everywhere it survives. Behavior byte-identical: same ngModels, same i18n keys (plus two new renewals keys), same conditional rendering.

Current state verified (phases 1, 2, 5, 6 executed; tree clean; test baseline **347/348** — the one red is the pre-existing unrelated `UsersComponent` ⋮-toggle test):

- `users.component.html` create modal: six icon-prepend input-groups (username/password/email/mobile/first+last — conform to D1's icon use, **STAY**) + self-service switch (phase 5) + three pattern-A admin fields (role select 227–236, owner input 238–245, conditional group select 247–259).
- `renewals.component.html:4-11`: bare input + bare select — no wrapper, no placeholder, no label; the select is inert `cFormControl`.
- `receipts.component.html:6-13`: `c-input-group` + label-prepend «وضعیت» + `select cSelect` — **already the canonical toolbar-select shape → zero template change** (the reference implementation).
- `wallet.component.html:7-41`: four label-prepend input-groups + submit button; direction select is inert `cFormControl`.
- **The inert-attribute bug (the `cText` class of issue):** `FormControlDirective`'s selector is `input[cFormControl], textarea[cFormControl]` only — `select cFormControl` applies **nothing**. The real select directive is `FormSelectDirective` (`cSelect` → `.form-select`; receipts already uses it). Ten inert sites app-wide (see the sweep table).

## Scope

**In (5 work items):**
1. Users create modal: the three admin fields → pattern C (grid `row g-3`, `cLabel` + `cFormControl`/`cSelect`).
2. Renewals toolbar: search input-group (icon append) + sort select input-group (label-prepend) + 2 new i18n keys.
3. Wallet adjust row: four fields → pattern-C grid + `cSelect` on direction; one i18n value trim (the trailing «:» of `management.wallet.target`).
4. `cSelect` sweep: all ten inert `select cFormControl` sites → `cSelect` + `FormSelectDirective` import where missing.
5. Specs (one minimal DOM pattern assertion per touched page, phase-2 precedent) + Docs/38 records (§5 row 3, D6 refinement) + Docs/18 §4 rows for the new assertions.

**Out:** receipts (reference, zero change); the icon-prepend fields (D1-conformant); the users set-role/set-group modal layouts (only their select directive is fixed — not their markup); hints → `c-callout` (phase 4); the renewals/plans/groups table wrapper + loading states (phase 7); toolbar alignment + `mat-elevation-z8` of the wrapped tables (phase 8); the pre-existing `UsersComponent` red (fate registered in phase 1's §5 row); `user-detail-modal` (already pattern C).

## Resolved decisions (decided, not to re-litigate)

| # | Decision | Evidence |
|---|---|---|
| 1 | **D6 resolved — two canonical toolbar shapes:** (a) text search = `c-input-group` + `cFormControl` with placeholder + clickable `cInputGroupText` search icon — the users-search shape (`users.component.html:8-14`); (b) single select = `c-input-group` + short label-prepend + `cSelect` — the receipts-filter shape (`receipts.component.html:6-13`). Both references exist in code; nothing new is invented | the two existing shapes; Docs/38 D6's "input-group آیکونی/برچسبی" |
| 2 | **Wallet adjust = pattern-C grid**, not icon-groups: four labeled fields is a form; D1 bans long Persian label-prepends. `row g-3` + `col-12 col-sm-6 col-xl-3` per field; the submit button moves to a `div class="mt-3"` after the grid (the user-detail profile-form precedent). The one-line → two-line layout change on wide screens is expected and accepted | `user-detail-modal.component.html:86-95` (same actions-row shape); original `wallet.component.html:7-41` |
| 3 | The users icon-prepend input-groups **stay** (D1 allows icons); only the three label-prepend groups migrate | Docs/38 D1 |
| 4 | Selects take `cSelect` everywhere in scope **plus the full retro-sweep** (servers phase-2 leftovers, plans, users set-role/set-group) — the inert attribute is exactly the dead-code class Docs/38 D5 removes; one mechanical change, one commit | `grep select cFormControl` → 10 sites; phase-2 §5 note |
| 5 | i18n: `management.renewals` gains `"filter": "جستجوی اکانت…"` and `"sort": "مرتب‌سازی"`; `management.wallet.target` value trimmed to «حساب» (a top label must not end with «:»); all other keys reused unchanged | `management.json:308-319` (renewals has only title+columns); `:236` «حساب:»; wording aligned with `users.search` / `receipts.filter` |
| 6 | Users admin block layout mirrors phase 2's server modal: role‖owner as `col-md-6` pair, conditional group full-width `col-12`; ids `createUserRole` / `createUserOwner` / `createUserGroup` with `cLabel for=`; owner keeps `ltr` + placeholder; bindings `[ngModelOptions]="{ standalone: true }"` byte-identical; the `@if (!create_owner.trim())` condition untouched | `servers.component.html:210-253` (the pattern-C pairs); `users.component.html:226-260` |
| 7 | Renewals icon infra: `readonly icons = ICON_SUBSET` + `IconDirective` in imports (the users mechanism; `cilMagnifyingGlass` is already in the subset) — the search icon append triggers `reload()` exactly like the users search and `keyup.enter` | `users.component.ts:121` (`readonly icons = ICON_SUBSET`), `@icons/icon-subset.ts` |
| 8 | Specs: no existing DOM assertion breaks (verified — renewals' only select query is `select option` which survives the wrapper; wallet has zero DOM queries; users create tests drive component properties). Add **one** minimal pattern assertion per touched page (users: label+`form-select` on the admin block; renewals: the search input-group + `select.form-select`; wallet: zero `c-input-group` in the adjust card + `label[for="walletTarget"]`) | grep over the three spec files; phase-2 §5 precedent |
| 9 | Docs in the same session: Docs/38 §5 row 3 filled + the D6 decision cell rewritten to the two resolved shapes (the phase-6 "refine D2" precedent) + Docs/18 §4 rows for the three new assertions | Docs/38 §5 phase-6 row; Docs/18 governance rule |

## Markup sketches

**Users create modal** (replaces the whole `@if (isAdmin)` block, lines 226–260):

```html
@if (isAdmin) {
  <div class="row g-3">
    <div class="col-md-6">
      <label cLabel for="createUserRole">{{ "management.users.fields.role" | translate }}</label>
      <select cSelect id="createUserRole" [(ngModel)]="create_role" [ngModelOptions]="{ standalone: true }">
        @for (role of roles; track role) {
          <option [ngValue]="role">{{ roleTitle(role) }}</option>
        }
      </select>
    </div>
    <div class="col-md-6">
      <label cLabel for="createUserOwner">{{ "management.users.fields.owner" | translate }}</label>
      <input cFormControl id="createUserOwner" class="ltr" type="text" [(ngModel)]="create_owner"
        [ngModelOptions]="{ standalone: true }"
        [placeholder]="'management.users.fields.owner-holder' | translate" />
    </div>
    @if (!create_owner.trim()) {
      <div class="col-12">
        <label cLabel for="createUserGroup">{{ "management.users.fields.group" | translate }}</label>
        <select cSelect id="createUserGroup" [(ngModel)]="create_group_id" [ngModelOptions]="{ standalone: true }">
          <option [ngValue]="null">website</option>
          @for (group of groups; track group.id) {
            <option [ngValue]="group.id">{{ group.title }}</option>
          }
        </select>
      </div>
    }
  </div>
}
```

**Renewals toolbar** (replaces lines 4–11):

```html
<div class="d-flex flex-wrap gap-2 mb-3">
  <c-input-group>
    <input cFormControl class="ltr" type="text" [(ngModel)]="username"
      [placeholder]="'management.renewals.filter' | translate" (keyup.enter)="reload()" />
    <span cInputGroupText class="pointer" (click)="reload()">
      <svg [cIcon]="icons.cilMagnifyingGlass"></svg>
    </span>
  </c-input-group>
  <c-input-group>
    <span cInputGroupText>{{ "management.renewals.sort" | translate }}</span>
    <select cSelect [(ngModel)]="sort" (ngModelChange)="reload()">
      @for (key of sorts; track key) {
        <option [value]="key">{{ "management.renewals.columns." + key | translate }}</option>
      }
    </select>
  </c-input-group>
</div>
```

**Wallet adjust** (replaces the flex row of lines 7–41; the `c-card`/`h3` title frame stays):

```html
<div class="row g-3">
  <div class="col-12 col-sm-6 col-xl-3">
    <label cLabel for="walletTarget">{{ "management.wallet.target" | translate }}</label>
    <input cFormControl id="walletTarget" class="ltr" type="text" [(ngModel)]="target"
      [placeholder]="'management.wallet.target-holder' | translate" (keyup.enter)="applyTarget()" />
  </div>
  <div class="col-12 col-sm-6 col-xl-3">
    <label cLabel for="walletDirection">{{ "management.wallet.adjust.direction" | translate }}</label>
    <select cSelect id="walletDirection" [(ngModel)]="direction">
      @for (item of directions; track item) {
        <option [ngValue]="item">
          {{ "management.wallet.direction." + (item === 1 ? "credit" : "debit") | translate }}
        </option>
      }
    </select>
  </div>
  <div class="col-12 col-sm-6 col-xl-3">
    <label cLabel for="walletAmount">{{ "management.wallet.adjust.amount" | translate }}</label>
    <input cFormControl id="walletAmount" class="digits" type="number" min="1" [(ngModel)]="amount" />
  </div>
  <div class="col-12 col-sm-6 col-xl-3">
    <label cLabel for="walletDescription">{{ "management.wallet.adjust.description" | translate }}</label>
    <input cFormControl id="walletDescription" type="text" [(ngModel)]="description"
      [placeholder]="'management.wallet.adjust.description-holder' | translate" />
  </div>
</div>
<div class="mt-3">
  <button cButton color="primary" [disabled]="busy" (click)="submitAdjust()">
    <svg [cIcon]="icons.cilDollar" class="me-1"></svg>
    {{ "management.modals.submit" | translate }}
  </button>
</div>
```

**`cSelect` sweep** (attribute swap only, `id`/ngModel/class untouched; add `FormSelectDirective` to the component `imports` where missing):

| File:line | Field |
|---|---|
| `users.component.html:231,252` | create role + group (covered by the pattern-C rewrite above) |
| `users.component.html:304,328` | set-role / set-group prompt modals |
| `servers.component.html:227,251,337,414` | phase-2 leftovers: realm, os, transport, realm-capacity-mode |
| `wallet.component.html:17` | direction (covered by the grid rewrite above) |
| `plans.component.html:87` | plan-group select |
| `renewals.component.html:6` | sort (covered by the toolbar rewrite above) |

## Steps

1. **Worktree sanity:** `pwd` → the worktree; `git status` clean. Edit only worktree-relative paths (`Frontend/src/…`) — the absolute-path trap of phases 2/6.
2. `users.component.html` + `.ts` — the admin-block rewrite; imports add `FormLabelDirective` + `FormSelectDirective` (both the import statement AND the `@Component.imports` array — the NG0304 trap); also `cSelect` on lines 304/328.
3. `renewals.component.html` + `.ts` — the toolbar rewrite; imports add `InputGroupComponent`, `InputGroupTextDirective`, `FormSelectDirective`, `IconDirective`; `readonly icons = ICON_SUBSET` + its import.
4. `wallet.component.html` + `.ts` — the grid rewrite; imports **remove** `InputGroupComponent`/`InputGroupTextDirective`, add `FormLabelDirective` + `FormSelectDirective`.
5. The sweep: `servers.component.html` (4 lines) + `.ts`, `plans.component.html:87` + `.ts` — `cFormControl` → `cSelect` on the listed selects; add `FormSelectDirective`.
6. i18n `Frontend/public/texts/management.json`: renewals section gains `filter` + `sort`; wallet `target` loses the trailing «:». Preserve the file's 2-space format.
7. Specs: one pattern assertion per page (users admin-block label/`form-select`; renewals search input-group + `select.form-select`; wallet zero input-groups + `label[for="walletTarget"]`). Keep them inside existing tests where one fits (renewals' first render test; wallet's first test; users' «create for the admin carries the explicit role and owner» test after `openCreate()` + `detectChanges()`).
8. Validation: `cd Frontend && yarn test --watch=false --browsers=FirefoxHeadless` — expect **347/348 + the three new assertions green**; a *second* red means this phase broke something.
9. Visual check (light + dark): users create modal admin block (role‖owner pair, conditional group full-width, manager vs admin rendering); renewals toolbar (search icon click + Enter both reload; sort select shows `form-select` chrome now); wallet adjust grid (target LTR, amount digits, direction select, button row); servers modal selects finally show `form-select` chrome (the phase-2 leftover fix — confirm it was visibly broken before).
10. Report: fill the phase-3 row of Docs/38 §5 + rewrite the D6 cell to the two canonical toolbar shapes + add the Docs/18 §4 rows for the three assertions — **re-read Docs/38 at that moment** (the §5-write discipline), one short docs edit immediately before the phase's last commit.

## Commits (2 code + 1 docs + the plan file)

1. `feat(users): create-modal admin fields to the canonical pattern (Docs/38 phase 3)` — users modal + spec + the two prompt-modal `cSelect` swaps.
2. `feat(frontend): canonical toolbars for renewals and wallet + the cSelect sweep (Docs/38 phase 3)` — renewals + wallet + servers/plans sweep + i18n + specs.
3. `docs: record Docs/38 phase 3 execution and refine D6` — §5 row 3 + D6 cell + Docs/18 rows + this plan file (the prior phases' `docs: add the phase-N session plan` pattern — fold the plan file in here or commit it first, matching phase 5's ordering).

## Risks / watch-points

- **Absolute-path trap (hit twice already):** edit worktree-relative paths only; if an edit lands on the main checkout, `git restore` there and redo in the worktree.
- **NG0304:** every new directive goes into the `@Component.imports` array, not just the import statement.
- `cLabel` alone is enough (the directive's host classes add `form-label`) — phase 2 proved it; do not add a redundant `class="form-label"`.
- The users group field's `@if (!create_owner.trim())` reacts to typing in the owner input — keep the condition verbatim or the create-form tests' owner-trim flow changes.
- The renewals sort select previously had **no visible label**; adding «مرتب‌سازی» is the intended D6 shape, not scope creep.
- Don't "improve" en route: no callouts (phase 4), no table wrappers/loading (phase 7), no `mat-elevation-z8` change (phase 8), no receipts edits (zero-change reference).
- Baseline 347/348; the pre-existing `UsersComponent` red stays red — do not chase or "fix" it in this phase.
