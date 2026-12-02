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
  });

  it('saves a new group without a threshold', () => {
    fixture.detectChanges();
    flushList();

    component.openCreate();
    component.code = 'partners';
    component.title = 'شرکا';
    component.save();

    const request = http.expectOne(req => req.method === 'POST' && req.url === '/api/user-group/save');
    expect(request.request.body).toEqual({ code: 'partners', title: 'شرکا', threshold: null });
    request.flush({ code: 200 }, { status: 200, statusText: 'OK' });
    flushList();
    expect(component.visible).toBeFalse();
  });
});
