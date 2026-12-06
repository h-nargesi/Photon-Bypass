import { Component, EventEmitter, Input, Output, forwardRef, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import {
  ControlValueAccessor,
  FormControl,
  NG_VALUE_ACCESSOR,
  ReactiveFormsModule,
} from '@angular/forms';
import {
  MatAutocompleteModule,
  MatAutocompleteSelectedEvent,
} from '@angular/material/autocomplete';
import { Subject, catchError, debounceTime, of, switchMap } from 'rxjs';
import { FormControlDirective } from '@coreui/angular';
import { UserRow } from '../../@models';
import { TranslationPipe, TranslationService } from '../../@services';
import { UsersService } from '../../management/users/users.service';

/**
 * Searchable panel-user picker (Docs/40): a CoreUI-styled text input with a
 * Material autocomplete panel over the server-side user search
 * (`GET /api/user/list?search=` — first page only, never a full client list).
 *
 * The value stays a plain username string: free text is valid (the server
 * re-validates access at `LoadJobContext(target)` and the `/wallet?target=`
 * deep link prefills a value that was never searched), and an empty value
 * detaches — so `requireSelection` on the trigger must stay off.
 */
@Component({
  selector: 'app-user-picker',
  templateUrl: './user-picker.component.html',
  styleUrl: './user-picker.component.scss',
  imports: [
    ReactiveFormsModule,
    FormControlDirective,
    MatAutocompleteModule,
    TranslationPipe,
  ],
  providers: [
    {
      provide: NG_VALUE_ACCESSOR,
      useExisting: forwardRef(() => UserPickerComponent),
      multi: true,
    },
  ],
})
export class UserPickerComponent implements ControlValueAccessor {
  /** Passed through to the inner input so a host `label[for]` keeps matching. */
  @Input() id = '';

  /** Overrides the default (`user-picker.placeholder`) placeholder text. */
  @Input() placeholder?: string;

  /** Fires when the user picks an option (Enter/mouse), after the value was written. */
  @Output() selected = new EventEmitter<string>();

  readonly control = new FormControl<string>('');
  rows: UserRow[] = [];
  loading = false;

  private readonly service = inject(UsersService);
  private readonly translation = inject(TranslationService);

  private readonly search$ = new Subject<string>();

  /// The term of the last triggered search — a repeated focus does not re-fetch.
  private lastSearched?: string;

  private onChange?: (value: string) => void;
  private onTouched?: () => void;

  constructor() {
    // Typing (and an option pick — Material writes it into the input) both
    // propagate the raw string to the host form immediately.
    this.control.valueChanges.pipe(takeUntilDestroyed()).subscribe((value) => {
      this.onChange?.(value ?? '');
      this.beginSearch(value ?? '');
    });

    this.search$
      .pipe(
        debounceTime(300),
        switchMap((term) =>
          this.service.list(term.trim() || undefined, 1).pipe(
            // a failed search keeps the previous options, silently
            catchError(() => of(undefined)),
          ),
        ),
        takeUntilDestroyed(),
      )
      .subscribe((result) => {
        this.loading = false;
        if (result) this.rows = result.items ?? [];
      });
  }

  get placeholderTitle(): string {
    return this.placeholder ?? this.translation.translate('global.user-picker.placeholder');
  }

  get emptyResult(): boolean {
    return !this.loading && this.rows.length < 1;
  }

  fullname(row: UserRow): string {
    return [row.name, row.surname].filter(Boolean).join(' ');
  }

  onFocus(): void {
    this.beginSearch(this.control.value ?? '');
  }

  onBlur(): void {
    this.onTouched?.();
  }

  onOptionSelected(event: MatAutocompleteSelectedEvent): void {
    this.selected.emit(String(event.option.value ?? ''));
  }

  writeValue(value: string | null): void {
    // emitEvent: false — a host-side write (deep-link prefill, form reset)
    // displays without firing a search or echoing back through onChange.
    this.control.setValue(value ?? '', { emitEvent: false });
  }

  registerOnChange(fn: (value: string) => void): void {
    this.onChange = fn;
  }

  registerOnTouched(fn: () => void): void {
    this.onTouched = fn;
  }

  setDisabledState(disabled: boolean): void {
    if (disabled) this.control.disable();
    else this.control.enable();
  }

  /// `loading` turns on synchronously so the open panel shows the loading row
  /// through the debounce window too — no «no match» flash before the response.
  private beginSearch(term: string): void {
    if (this.lastSearched === term) return;

    this.lastSearched = term;
    this.loading = true;
    this.search$.next(term);
  }
}
