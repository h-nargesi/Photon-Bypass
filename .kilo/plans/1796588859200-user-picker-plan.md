# Searchable user picker — wallet target + owner fields

The wallet-page «حساب» field becomes a selectable, **searchable** user menu (too many users for a plain `<select>`), and the same treatment goes to the two owner fields on the users page (user's choice: all three consumers in one change).

**Scope: frontend only.** No backend, DB, or C# change — the access-scoped paged search already exists: `GET /api/user/list?search=&page=` (UserController.cs:33, ManagerPolicy; `/wallet` route is `adminGuard` per app.routes.ts:94, owner fields are admin-gated).

CoreUI has no autocomplete/typeahead component; the project already uses `@angular/material` 19 → **`MatAutocomplete`**. Material theming already has a home: `Frontend/src/scss/_material.scss` (mat.table/paginator/select/tooltip/datepicker-overrides with `var(--cui-*)` + global `.mat-mdc-option` font).

## Decisions

- **D1 — shared component.** `app-user-picker` in `Frontend/src/app/@components/user-picker/` (sibling of `axis-buttons` / `choice-cards` / `captcha-input`; file layout ts/html/scss/spec). Implements `ControlValueAccessor` so every consumer's `[(ngModel)]` keeps working unchanged. `@Input() id` passes through to the inner input (keeps `label[for="walletTarget"]` matching); `@Input() placeholder` defaults to the global key. Internal state via a `FormControl` (valueChanges drives the search; CVA proxies writeValue/registerOnChange).
- **D2 — server-side search, never a full client list.** On input focus and on term change: `debounceTime(300)` + `distinctUntilChanged` + `switchMap` → `UsersService.list(term.trim() || undefined, 1)`; only the first page (20 `UserRow`s) feeds the options. Empty term = plain page-1 browse (no `search` param); any typed term searches. `takeUntilDestroyed` cleanup. While a search is in flight the panel shows a muted loading row; only a settled empty result shows the no-match row (no "no match" flash before the response). A failed request keeps the previous options, silently.
- **D3 — option row.** `[value]="row.username"`; line = `username` (`.ltr`, strong) + `name surname` as `text-body-secondary`. No balance/role in the option (Docs/35 display rules stay untouched).
- **D4 — free text stays valid; the picker is an aid, not a validator.** Server re-validates access at `LoadJobContext(target)`; the `/wallet?target=` deep link (user card, IDEAS 5 D7) prefills a value that was never searched. Empty value = empty string, so set-owner's detach (`submitOwner` → `|| null`) keeps working. Material 19 offers `[requireSelection]` on the trigger — it must stay **off** (default); enabling it would break deep-link prefill and owner detach.
- **D5 — theming via the Material partial, no global selectors.** Panel/option colors through `@include mat.autocomplete-overrides(...)` in `Frontend/src/scss/_material.scss` with `var(--cui-*)` tokens — the exact pattern the file already uses for `mat.select-overrides` (`panel-background-color: var(--cui-body-bg)`, option font). The `.mat-mdc-option` font override already present covers autocomplete options. Component SCSS stays local and minimal; **no `ViewEncapsulation.None`, no `.user-picker-panel` global rules** unless a token gap remains — then the leftover goes in `_material.scss` (still no raw hex: `yarn check-theme` must pass).
- **D6 — overlay stacking fix, in `_material.scss`.** CDK overlay container defaults to z-index 1000; CoreUI/Bootstrap modal sits at 1050/1055 — inside the create-user and set-owner modals the panel would render *behind* the modal. Add `.cdk-overlay-container { z-index: 1060; }` to `_material.scss` (above modal 1055, below popover 1070 / toast 1090 — the app's `ToasterComponent` messages stay on top). This also fixes the latent same bug for the existing history datepicker. Verify visually in a dev run (Karma cannot catch stacking).
- **D7 — i18n.** New `user-picker` namespace in `Frontend/public/texts/global.json` (shared component, not management-owned): `placeholder` («نام کاربر را جستجو…»), `no-match` («کاربری یافت نشد»), `loading` («در حال جستجو…»). Existing field labels stay in `management.json`; the now-dead `management.wallet.target-holder` and `management.users.fields.owner-holder` keys are removed (grep for other usages first).
- **D8 — consumers (all three).**
  1. `management/wallet/wallet.component.html:9-12` — replace the free-text input with `<app-user-picker id="walletTarget" [(ngModel)]="target" (selected)="applyTarget()" />`; **keep** `(keyup.enter)` → Enter-select fires `(selected)` then keyup, free text applies straight away. Make `applyTarget()` a no-op when the target equals the last-loaded one (dedupe + safe paginator re-load).
  2. `management/users/users.component.html:240-245` — `create_owner` (standalone `[ngModelOptions]` preserved) becomes the picker; the `@if (!create_owner.trim())` group-select interplay keeps working (CVA writes the same string property).
  3. `management/users/users.component.html:343-362` — `new_owner` in the set-owner modal becomes the picker; **remove** `(keyup.enter)="submitOwner()"` (Enter selects an option; POST is not idempotent — submit stays on the button). While touching the modal, give the field a `cLabel` (Docs/38 pattern C: the create form has one, this modal relies on placeholder only today).
- **D9 — tests.**
  - New `user-picker.component.spec.ts`, modeled on `captcha-input.component.spec.ts` (provideHttpClient + HttpTestingController + `API_BASE_URL '/api'` + provideNoopAnimations): browse load on focus (`GET /api/user/list?page=1`); debounced term change issues `GET /api/user/list?search=ab&page=1` (fakeAsync + `tick(300)`); supersession — stale request already sent must still be `expectOne`+flushed (HttpTestingController queues the sent request even though `switchMap` dropped it — unflushed = `http.verify()` failure); picking an option writes the username through the CVA (host wrapper with `[(ngModel)]` or `writeValue` + changed-spy) and emits `(selected)`; settled empty result renders the no-match row.
  - `wallet.component.spec.ts` — all six tests stay green: the picker fetches on focus only and the fixture never focuses → no extra `/api/user/list` expectations; pattern-C assertions (`label[for="walletTarget"]` is `form-label`, no `c-input-group`) must keep passing.
  - `users.component.spec.ts` — owner tests set component fields directly (e.g. `create_owner = '  boss  '`, line 290) and modals stay closed → no picker requests; expect no changes beyond imports.
- **D10 — docs (docs-first, same change).** New `Docs/40-user-picker.md` decision record (problem, D1–D8, consumers, follow-up candidates: renewals filter, other target inputs). `Docs/38` §5 new phase row for the picker. `Docs/18` §4 matrix rows for the new spec. `AGENTS.md`: conventions-table row («pick a panel user on an admin surface → the shared `UserPickerComponent` over `/api/user/list`, never a free-text username input») + Index entry for Docs/40.
- **D11 — commits (small themed).** 1) shared component + spec + global.json + `_material.scss` theming/z-index + Docs/40/38/18 + AGENTS.md; 2) wallet consumer + spec; 3) users owner fields (+ dead-key cleanup).

## Tasks (ordered)

1. `@components/user-picker/` — ts/html/scss/spec (D1–D4); global.json keys; `_material.scss`: `mat.autocomplete-overrides` + `.cdk-overlay-container` z-index (D5/D6).
2. Wallet integration (D8.1) + wallet spec run.
3. Users integration, both owner fields (D8.2/D8.3) + users spec run.
4. Docs updates (D10).
5. Validation: `cd Frontend && yarn test --watch=false --browsers=FirefoxHeadless`, `yarn check-theme`, `yarn build` (no lint script exists).
6. Manual check in a dev run (`yarn start` + backend): typing filters server-side, picking reloads history, `/wallet?target=sub1` deep link prefills, panel renders **above** the create-user and set-owner modals and below toasts, RTL intact, Enter-select + Enter-free-text both apply exactly one history load.

## Out of scope

- Backend/DB: none.
- Renewals filter and users-table search (stay table-filter UX).
- Docs/38 phase 11 items (breadcrumb / capacity progress).
- Making the wallet page reachable to managers (route stays `adminGuard`).
- Loading all users client-side; any `requireSelection` validation.

## Key files

- New: `Frontend/src/app/@components/user-picker/user-picker.component.{ts,html,scss,spec.ts}`, `Docs/40-user-picker.md`
- Edit: `management/wallet/wallet.component.{html,spec.ts}`, `management/users/users.component.html`, `public/texts/{global,management}.json`, `scss/_material.scss`, `Docs/18`, `Docs/38`, `AGENTS.md`
- Data source (read-only): `management/users/users.service.ts:17` (`list(search, page)`), `@models/data-model/user-row.ts` (`UserRow`)

## Risks

- **Stacking (D6)** is the one integration risk Karma cannot see — the manual dev-run check is mandatory before done.
- `mat.autocomplete-overrides` token names must be verified against the installed Material 19.2 at build time (mirror the sibling `mat.select-overrides` usage; fallback per D5).
- Enter-key interplay is fully handled by the dedupe in `applyTarget` (wallet) and the removed keyup submit (owner modal) — no other guards needed.
