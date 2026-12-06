# Phase 5 — btn-check mode toggles + form-switch booleans (Docs/38)

Phase 5 of `Docs/38-coreui-ui-unification.md` (D4). Goal: the two hand-rolled mode toggles become the CoreUI canonical **radio toggle buttons** (`class="btn-check"` input + `cButton cFormCheckLabel` label inside `c-button-group`), and the four boolean checkboxes become **`c-form-check [switch]`**. Behavior stays byte-identical: same ngModel bindings, same i18n keys, same conditional rendering, same ids.

Verified against the official CoreUI Angular docs («Checks & Radios» → *Toggle buttons* / *Switch*) and the worktree's current state (phases 1, 2, 6 executed; the five sites below are untouched).

## Scope

**In (6 sites):**
1. `Frontend/src/app/renewal/renewal.component.html:6-17` — mode toggle (renew / new-account) → radio toggle buttons.
2. `Frontend/src/app/payment/payment.component.html:93-102` — receipt mode (file / text) → radio toggle buttons.
3. `Frontend/src/app/management/servers/servers.component.html:262-266` — feature flags → switches (inside the existing `d-flex flex-wrap gap-3` row).
4. `Frontend/src/app/management/servers/servers.component.html:403-405` — realm `active` → switch (hint `small` under it stays).
5. `Frontend/src/app/management/plans/plans.component.html:106-109` — plan `active` → switch.
6. `Frontend/src/app/management/users/users.component.html:218-224` — create `self-service` → switch (keeps `[ngModelOptions]="{ standalone: true }"`).

**Out:** the plans realm checkboxes (`plans.component.html:141-153` — multi-select, NOT booleans, stay `form-check`); hints (phase 4); toolbar/labels (phase 3/8); no new i18n keys; no `cForm`/validation wrappers; no spec refactors beyond the optional assertion below.

## Resolved decisions (ambiguities — decided, not to re-litigate)

| # | Decision | Evidence |
|---|---|---|
| 1 | Renewal toggle binds **one-way** `[ngModel]="mode"` + `(ngModelChange)="switchMode($event)"` — never `[(ngModel)]`: two-way would set `mode` before `switchMode`'s refusal guard runs; one-way springs the radio back after a refused change | `renewal.component.ts:312-317` refuses `'new-account'` when `!canStartNewAccount`; toggle renders only under `@if (hasAccounts && canStartNewAccount)` but the guard must still hold |
| 2 | Payment toggle uses `[(ngModel)]="receipt_mode"` (two-way) — plain property, no setter logic | `payment.component.ts:61,124-126` |
| 3 | Labels keep the existing dynamic color binding `[color]="… ? 'primary' : 'secondary'"` (and `size="sm"` on renewal) — the look stays recognizable; `.btn-check:checked + .btn` adds CoreUI's active shading on top. This is the D4 wording «حالت active از رنگ» | current `renewal.component.html:8,12`; CoreUI `_buttons.scss:92` |
| 4 | Wrapper = `c-button-group` **component** (canonical), replacing the raw `div.btn-group`; radio input = plain `class="btn-check"` (NO `cFormCheckInput` — the docs' toggle-button pattern), with shared `name`, unique `id`, `autocomplete="off"` | CoreUI Angular docs «Radio toggle buttons» |
| 5 | Radio values: renewal = string literals `value="renew"` / `value="new-account"`; payment = `[value]="receipt_modes.File"` / `.Text` (string enum `'file'`/`'text'` — Angular's radio `value` input accepts bound non-attribute values) | `payment.component.ts:29-31` |
| 6 | Switch = `c-form-check [switch]="true"` **component** (not raw `div.form-check.form-switch`); input keeps `cFormCheckInput type="checkbox"` + the same id + the same ngModel; label keeps `cFormCheckLabel [for]`. Drop the redundant `class="form-check-input"` (plans:107) and the old-layout alignment `class="mt-0"` (servers:263,404) | CoreUI Angular docs «Switch» |
| 7 | Feature switches keep ids `feature{flag}`; realm switch keeps `realm-active`; the `small` hint under the realm switch stays | `servers.component.spec.ts:144,174` assert `input[id^="feature"]` / `input[id="feature…"]`; phase-2 note on hint placement |
| 8 | No spec additions required — no existing assertion covers any of the six sites (verified by grep: no `switchMode` / `renewal.mode` / `receipt-mode` / `realm-active` / `plan-active` / `createSelfService` DOM queries; the payment spec sets `receipt_mode` directly). **Optional, minimal, recommended:** one assertion in the renewal spec's first-purchase test that the mode radio pair renders and the checked one follows `component.mode` (matches the phase-2 precedent of one pattern assertion per site) | grep over the five spec files |
| 9 | No `(click)` handlers on the labels — the docs' examples carry them only because they force reactive-form values; `label[for]` toggles the radio natively and ngModel carries the change | CoreUI Angular docs toggle-button examples |

## Concrete markup

**Renewal header** (replaces lines 6-17; note `@if` wrapper unchanged):

```html
@if (hasAccounts && canStartNewAccount) {
  <c-button-group>
    <input type="radio" class="btn-check" name="renewalMode" value="renew" id="renewal-mode-renew"
           autocomplete="off" [ngModel]="mode" (ngModelChange)="switchMode($event)" />
    <label cButton cFormCheckLabel for="renewal-mode-renew" size="sm"
           [color]="mode === 'renew' ? 'primary' : 'secondary'">
      {{ 'renewal.mode.renew' | translate }}
    </label>
    <input type="radio" class="btn-check" name="renewalMode" value="new-account" id="renewal-mode-new-account"
           autocomplete="off" [ngModel]="mode" (ngModelChange)="switchMode($event)" />
    <label cButton cFormCheckLabel for="renewal-mode-new-account" size="sm"
           [color]="mode === 'new-account' ? 'primary' : 'secondary'">
      {{ 'renewal.mode.new-account' | translate }}
    </label>
  </c-button-group>
}
```

**Payment** (replaces lines 93-102): same shape — `[(ngModel)]="receipt_mode"`, `[value]="receipt_modes.File"` / `.Text`, ids `receipt-mode-file` / `receipt-mode-text`, no `size`, `class="mb-3"` moves onto `c-button-group`.

**Feature switch** (servers, replaces the inner `div.form-check` of lines 262-266):

```html
<div class="d-flex flex-wrap gap-3">
  @for (flag of feature_flags; track flag) {
    <c-form-check [switch]="true">
      <input cFormCheckInput type="checkbox" [id]="'feature' + flag" [(ngModel)]="feature_state[flag]" />
      <label cFormCheckLabel [for]="'feature' + flag">{{ featureTitle(flag) }}</label>
    </c-form-check>
  }
</div>
```

Realm-active / plan-active / self-service: the same `div.form-check` → `c-form-check [switch]="true"` swap, ids and ngModel untouched.

## Steps

1. `renewal.component.html` + `.ts` — markup per above; imports add `ButtonGroupComponent` + `FormCheckLabelDirective` (both the import statement AND the `@Component.imports` array — the NG0304 trap of phase 1).
2. `payment.component.html` + `.ts` — same two additions (`ButtonDirective` already imported).
3. `servers.component.html` (2 sites) + `.ts` — add `FormCheckComponent` (FormCheckInput/Label already imported).
4. `plans.component.html` + `.ts` — add `FormCheckComponent`.
5. `users.component.html` + `.ts` — add `FormCheckComponent`.
6. Specs: expected impact none (verified). Optional minimal assertion per decision 8.
7. Validation: `cd Frontend && yarn test --watch=false --browsers=FirefoxHeadless` — expect **347/348**: the only red is the pre-existing unrelated `UsersComponent` «each row has exactly one ⋮ toggle» (external commit `a1ba58c`; fate registered for phase 10 — do not chase it here).
8. Visual check (light + dark): renewal header toggle (active shading, arrow-key navigation between the two radios is new and expected), payment receipt mode, servers feature row + realm active, plans active, users self-service — switch sits on the correct RTL side (CoreUI `form-check` is `padding-inline-start`-based, RTL-aware).
9. Report: fill the phase-5 row of `Docs/38` §5 (date, commits, deviations, tests) in one short edit immediately before the phase's last commit, **re-reading the file at that moment** (the §5-write discipline of phases 2/6).

## Commits (2, themed — as the Docs/38 phase-5 row prescribes)

1. `feat(renewal): radio toggle buttons for the renewal mode (Docs/38 phase 5)`
2. `feat(frontend): form-switch booleans and the payment receipt mode toggle (Docs/38 phase 5)` — payment + servers + plans + users + the Docs/38 §5 row (template one-liners sharing one pattern; split further only if review asks)

## Risks / watch-points

- **The absolute-path trap — phases 2 and 6 both hit it:** edit ONLY worktree-relative paths from the worktree cwd (`Frontend/src/...`); an absolute `/home/ryan/.../photon-bypass/Frontend/...` path lands on the MAIN checkout and must be reverted (`git restore` there) before redoing the edit in the worktree.
- **NG0304 (phase 1 trap):** every new component/directive goes into the `@Component.imports` array, not just the import statement.
- Radio spring-back: if a refused selection sticks in manual testing, check that `mode` is bound one-way (`[ngModel]`, decision 1) and that both radios share `name="renewalMode"`.
- `mode === 'unavailable'` renders both radios unchecked — one-way writeValue matches neither; correct, no special case.
- Don't "improve" anything en route (no callouts — phase 4; no label/toolbar work — phase 3/8); mixing phases blurs review and the §5 report.
- Baseline is 347/348 — a *second* red means this phase broke something; investigate before committing.
