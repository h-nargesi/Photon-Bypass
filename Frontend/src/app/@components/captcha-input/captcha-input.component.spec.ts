import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideNoopAnimations } from '@angular/platform-browser/animations';
import { API_BASE_URL } from '../../@services/api-services/models/app-base-path';
import { CaptchaInputComponent } from './captcha-input.component';

describe('CaptchaInputComponent', () => {
  let http: HttpTestingController;
  let fixture: ComponentFixture<CaptchaInputComponent>;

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
    fixture = TestBed.createComponent(CaptchaInputComponent);
  });

  afterEach(() => {
    http.verify();
  });

  function flushCaptcha(id: string) {
    http.expectOne(req => req.method === 'GET' && req.url === '/api/auth/captcha').flush(
      { code: 200, data: { id, image: `data:image/png;base64,${id}`, expiresInSeconds: 180 } },
      { status: 200, statusText: 'OK' },
    );
  }

  it('fetches an image on init and renders it once available', () => {
    const element: HTMLElement = fixture.nativeElement;

    fixture.detectChanges(); // ngOnInit -> fetch
    expect(element.querySelector('.captcha-box')).toBeNull(); // no image yet

    flushCaptcha('cap-1');
    fixture.detectChanges();

    const image = element.querySelector<HTMLImageElement>('.captcha-image');
    expect(image?.src).toBe('data:image/png;base64,cap-1');
  });

  it('is empty until a code is typed, then exposes the headers', () => {
    const component = fixture.componentInstance;
    fixture.detectChanges();
    flushCaptcha('cap-1');

    expect(component.empty).toBeTrue();
    expect(component.headers()).toBeUndefined();

    component.code = '  AB2CD ';

    expect(component.empty).toBeFalse();
    expect(component.headers()).toEqual({
      'X-Captcha-Id': 'cap-1',
      'X-Captcha-Code': 'AB2CD',
    });
  });

  it('refresh replaces the challenge (single-use contract)', () => {
    const component = fixture.componentInstance;
    fixture.detectChanges();
    flushCaptcha('cap-1');

    component.refresh();
    flushCaptcha('cap-2');

    component.code = 'AB2CD';
    expect(component.headers()).toEqual({
      'X-Captcha-Id': 'cap-2',
      'X-Captcha-Code': 'AB2CD',
    });
  });

  it('uses the page prefix for its placeholder', () => {
    const component = fixture.componentInstance;
    component.prefix = 'register';
    fixture.detectChanges();
    flushCaptcha('cap-1');
    fixture.detectChanges();

    const input = fixture.nativeElement.querySelector('input.captcha-code-input');
    expect(input?.getAttribute('placeholder')).toBe('security code');
  });

  it('paints the empty code red after a refused submit (Docs/43 D7)', () => {
    const element: HTMLElement = fixture.nativeElement;
    const component = fixture.componentInstance;

    fixture.detectChanges();
    flushCaptcha('cap-1');
    component.submitted = true;
    fixture.detectChanges();

    // the input carries is-invalid — the CSS precondition that reveals
    // the feedback beside it (the old host-level element never showed)
    const input = element.querySelector('input.captcha-code-input');
    expect(input?.classList).toContain('is-invalid');
    expect(element.textContent).toContain('کد امنیتی الزامی است');

    // typing the code clears the red state before the next submit
    component.code = 'AB2CD';
    fixture.detectChanges();
    expect(input?.classList).not.toContain('is-invalid');
  });

  it('a failed image load is shown inline and can be retried', () => {
    const element: HTMLElement = fixture.nativeElement;

    fixture.detectChanges();
    http.expectOne(req => req.method === 'GET' && req.url === '/api/auth/captcha').flush(
      { code: 429, message: 'too many requests' },
      { status: 200, statusText: 'OK' },
    );
    fixture.detectChanges();

    const alert = element.querySelector<HTMLElement>('c-alert');
    expect(alert?.textContent).toContain('too many requests');
    expect(element.querySelector('.captcha-box')).toBeNull();

    alert!.querySelector<HTMLButtonElement>('button')!.click();
    flushCaptcha('cap-1');
    fixture.detectChanges();

    expect(element.querySelector('c-alert')).toBeNull();
    expect(element.querySelector<HTMLImageElement>('.captcha-image')?.src)
      .toBe('data:image/png;base64,cap-1');
  });
});
