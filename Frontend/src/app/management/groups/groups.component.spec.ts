import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideNoopAnimations } from '@angular/platform-browser/animations';
import { API_BASE_URL } from '../../@services';
import { GroupsComponent } from './groups.component';

describe('GroupsComponent', () => {
  let http: HttpTestingController;
  let fixture: ComponentFixture<GroupsComponent>;
  let component: GroupsComponent;

  const flushList = () => {
    http.expectOne(req => req.method === 'GET' && req.url === '/api/user-group/list')
      .flush({
        code: 200,
        data: [{ id: 1, code: 'website', title: 'وب‌سایت', threshold: null, isSystem: true, createdTitle: '' }],
      }, { status: 200, statusText: 'OK' });
  };

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideNoopAnimations(),
        { provide: API_BASE_URL, useValue: '/api' },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(GroupsComponent);
    component = fixture.componentInstance;
  });

  afterEach(() => http.verify());

  it('lists groups and refuses to delete the website group from the button state', () => {
    fixture.detectChanges();
    flushList();
    fixture.detectChanges();

    expect(component.rows.length).toBe(1);
    expect(component.rows[0].isSystem).toBeTrue();

    // Docs/38 phase 4 (D4): the page hint renders as a neutral callout
    expect(fixture.nativeElement.querySelector('c-callout.callout-secondary')?.textContent)
      .toContain('گروه فقط برای ادمین است');
  });

  it('saves a new group with a zero threshold by default', () => {
    fixture.detectChanges();
    flushList();

    component.openCreate();
    component.code = 'partners';
    component.title = 'شرکا';
    component.save();

    const request = http.expectOne(req => req.method === 'POST' && req.url === '/api/user-group/save');
    expect(request.request.body).toEqual({ code: 'partners', title: 'شرکا', threshold: 0 });
    request.flush({ code: 200 }, { status: 200, statusText: 'OK' });
    flushList();
    expect(component.visible).toBeFalse();
  });

  it('sends a numeric negative group threshold in Toman', () => {
    fixture.detectChanges();
    flushList();

    component.openEdit(component.rows[0]);
    component.threshold = -25_000;
    component.save();

    const request = http.expectOne({ method: 'POST', url: '/api/user-group/save' });
    expect(request.request.body).toEqual({ id: 1, title: 'وب‌سایت', threshold: -25_000 });
    request.flush({ code: 200 });
    flushList();
  });

  it('asks before deleting a group and deletes it on the confirmation only', () => {
    fixture.detectChanges();
    http.expectOne(req => req.method === 'GET' && req.url === '/api/user-group/list')
      .flush(
        {
          code: 200,
          data: [
            { id: 1, code: 'website', title: 'وب‌سایت', threshold: null, isSystem: true, createdTitle: '' },
            { id: 2, code: 'partners', title: 'شرکا', threshold: -5000, isSystem: false, createdTitle: '' },
          ],
        },
        { status: 200, statusText: 'OK' },
      );
    fixture.detectChanges();

    component.askRemove(component.rows[1]);

    // the first click only opens the confirmation
    expect(component.confirm_visible).toBeTrue();
    expect(component.deleting?.code).toBe('partners');
    http.expectNone(req => req.method === 'POST' && req.url === '/api/user-group/delete');

    component.remove();

    const request = http.expectOne(req => req.method === 'POST' && req.url === '/api/user-group/delete');
    expect(request.request.body).toEqual({ id: 2 });
    request.flush({ code: 200 }, { status: 200, statusText: 'OK' });
    flushList();

    expect(component.confirm_visible).toBeFalse();
  });

  it('never asks to delete the website group', () => {
    fixture.detectChanges();
    flushList();
    fixture.detectChanges();

    component.askRemove(component.rows[0]);

    expect(component.confirm_visible).toBeFalse();
  });

  it('wraps the table, spins in the header while loading, and shows the empty row only afterwards (Docs/38 phase 7)', () => {
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('c-card-header c-spinner')).not.toBeNull();
    expect(el.textContent).not.toContain('گروهی ثبت نشده است.');

    flushList();
    fixture.detectChanges();
    expect(el.querySelector('c-card-header c-spinner')).toBeNull();
    expect(el.querySelector('div.groups-table table')).not.toBeNull();
    expect(el.querySelector('.mat-elevation-z8')).toBeNull();

    component.reload();
    fixture.detectChanges();
    http.expectOne(req => req.method === 'GET' && req.url === '/api/user-group/list')
      .flush({ code: 200, data: [] }, { status: 200, statusText: 'OK' });
    fixture.detectChanges();
    expect(el.querySelector('c-card-header c-spinner')).toBeNull();
    expect(el.textContent).toContain('گروهی ثبت نشده است.');
  });
});
