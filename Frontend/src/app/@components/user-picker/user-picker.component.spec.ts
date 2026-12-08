import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component } from '@angular/core';
import { fakeAsync, flushMicrotasks, tick } from '@angular/core/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { FormsModule } from '@angular/forms';
import { OverlayContainer } from '@angular/cdk/overlay';
import {
  MatAutocomplete,
  MatAutocompleteModule,
  MatAutocompleteSelectedEvent,
  MatAutocompleteTrigger,
} from '@angular/material/autocomplete';
import { provideNoopAnimations } from '@angular/platform-browser/animations';
import { By } from '@angular/platform-browser';
import { PagedResult, PanelUserStatus, PanelUserType, UserRow } from '../../@models';
import { API_BASE_URL } from '../../@services';
import { UserPickerComponent } from './user-picker.component';

@Component({
  imports: [FormsModule, UserPickerComponent],
  template: `<app-user-picker [(ngModel)]="value" (selected)="picked = $event"></app-user-picker>`,
})
class PickerHost {
  value = '';
  picked?: string;
}

describe('UserPickerComponent (Docs/40)', () => {
  let http: HttpTestingController;
  let fixture: ComponentFixture<UserPickerComponent>;
  let component: UserPickerComponent;

  const row = (username: string, name?: string): UserRow => ({
    username,
    name,
    type: PanelUserType.Customer,
    canRenew: true,
    canCreateAccount: false,
    status: PanelUserStatus.Active,
    created: 0,
    createdTitle: '',
    accounts: [],
  });

  /// Matches the one open list request and answers it with `items`.
  const flushList = (search: string | null, items: UserRow[]) => {
    const request = http.expectOne(
      (req) => req.method === 'GET' && req.url === '/api/user/list',
    );
    expect(request.request.params.get('search')).toBe(search);
    expect(request.request.params.get('page')).toBe('1');
    const data: PagedResult<UserRow> = {
      page: 1,
      pageSize: 20,
      totalCount: items.length,
      totalPages: 1,
      items,
    };
    request.flush({ code: 200, data }, { status: 200, statusText: 'OK' });
  };

  const type = (value: string): void => {
    const input = fixture.nativeElement.querySelector('input');
    input.value = value;
    input.dispatchEvent(new Event('input'));
  };

  /// Opens the panel like a real focus does — the options live in the CDK
  /// overlay at document level, not inside the component element.
  const openPanel = (): HTMLElement[] => {
    const trigger = fixture.debugElement
      .query(By.css('input'))!
      .injector.get(MatAutocompleteTrigger);
    trigger.openPanel();
    fixture.detectChanges();
    return Array.from(document.querySelectorAll<HTMLElement>('mat-option'));
  };

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [UserPickerComponent, MatAutocompleteModule],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideNoopAnimations(),
        { provide: API_BASE_URL, useValue: '/api' },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(UserPickerComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  afterEach(() => {
    http.verify();
    TestBed.inject(OverlayContainer).ngOnDestroy();
  });

  it('focus loads the first page for browsing and renders the options', fakeAsync(() => {
    component.onFocus();
    tick(300);

    flushList(null, [row('boss', 'Ra'), row('sub1')]);

    const options = openPanel();
    expect(options.length).toBe(2);
    expect(options[0].textContent).toContain('boss');
    expect(options[0].textContent).toContain('Ra');
    expect(component.loading).toBeFalse();
  }));

  it('typing shows the loading row through the debounce window, then the term search', fakeAsync(() => {
    type('ab');
    expect(component.loading).toBeTrue();

    let options = openPanel();
    expect(options.length).toBe(1);
    expect(options[0].textContent).toContain('در حال جستجو…');

    tick(300);
    flushList('ab', [row('abby')]);
    fixture.detectChanges();

    options = Array.from(document.querySelectorAll<HTMLElement>('mat-option'));
    expect(options.length).toBe(1);
    expect(options[0].textContent).toContain('abby');
    expect(component.loading).toBeFalse();
  }));

  it('a superseded search is cancelled and cannot replace the newer results', fakeAsync(() => {
    type('a');
    tick(300);
    const stale = http.expectOne(
      (req) => req.method === 'GET' && req.url === '/api/user/list',
    );
    expect(stale.request.params.get('search')).toBe('a');

    type('ab');
    tick(300);
    const fresh = http.expectOne(
      (req) => req.method === 'GET' && req.url === '/api/user/list',
    );
    expect(fresh.request.params.get('search')).toBe('ab');

    // switchMap tore the stale subscription down — the mock backend marks the
    // request cancelled, so a late answer can never write back
    expect(stale.cancelled).toBeTrue();

    fresh.flush(
      { code: 200, data: { page: 1, pageSize: 20, totalCount: 1, totalPages: 1, items: [row('sub2')] } },
      { status: 200, statusText: 'OK' },
    );
    expect(component.rows.map((item) => item.username)).toEqual(['sub2']);
  }));

  it('a settled empty result shows the no-match row', fakeAsync(() => {
    component.onFocus();
    tick(300);

    flushList(null, []);
    expect(component.emptyResult).toBeTrue();

    const options = openPanel();
    expect(options.length).toBe(1);
    expect(options[0].textContent).toContain('کاربری یافت نشد.');
  }));

  it('the value flows both ways through ngModel — a host write lands, typing propagates', fakeAsync(() => {
    const host_fixture = TestBed.createComponent(PickerHost);
    const host = host_fixture.componentInstance;
    host.value = 'someone';
    host_fixture.detectChanges();
    // NgModel writes the initial model value through a microtask
    flushMicrotasks();
    host_fixture.detectChanges();

    const picker = host_fixture.debugElement.query(
      By.css('app-user-picker'),
    )!.componentInstance as UserPickerComponent;
    expect(picker.control.value).toBe('someone');

    // typing inside the picker pushes the raw string to the host form
    const input = host_fixture.nativeElement.querySelector('input');
    input.value = 'typed';
    input.dispatchEvent(new Event('input'));
    expect(host.value).toBe('typed');

    // the propagated term fires one debounced search — flush it
    tick(300);
    flushList('typed', [row('typed')]);
  }));

  it('a host write does not search, an option pick emits and writes the username', fakeAsync(() => {
    const host_fixture = TestBed.createComponent(PickerHost);
    const host = host_fixture.componentInstance;
    host.value = 'someone';
    host_fixture.detectChanges();
    flushMicrotasks();
    host_fixture.detectChanges();
    http.expectNone((req) => req.method === 'GET' && req.url === '/api/user/list');

    const picker = host_fixture.debugElement.query(
      By.css('app-user-picker'),
    )!.componentInstance as UserPickerComponent;

    // Material writes the picked username into the input, then the panel emits
    picker.control.setValue('boss');
    const panel = host_fixture.debugElement.query(
      By.css('mat-autocomplete'),
    )!.componentInstance as MatAutocomplete;
    panel.optionSelected.emit({
      source: panel,
      option: { value: 'boss' },
    } as MatAutocompleteSelectedEvent);
    expect(host.value).toBe('boss');
    expect(host.picked).toBe('boss');

    // the pick fired one debounced search for the exact username — flush it
    tick(300);
    flushList('boss', [row('boss')]);
  }));
});
