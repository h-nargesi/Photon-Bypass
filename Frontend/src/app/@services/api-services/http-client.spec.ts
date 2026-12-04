import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import { ResultStatus } from '../../@models';
import { LocalStorageService } from '../local-storage/local-storage-service';
import { HttpClientHandler } from './http-client';
import { API_BASE_URL } from './models/app-base-path';

describe('HttpClientHandler', () => {
  let handler: HttpClientHandler;
  let http: HttpTestingController;

  const transport_error_text =
    'ارتباط با سرور برقرار نشد؛ اتصال اینترنت یا در دسترس بودن سرور را بررسی کنید.';
  const error_text = 'خطا در تبادل داده.';
  const business_error_text = 'این نام کاربری قبلا استفاده شده است!';
  const server_fatal_text = 'خطای غیرمنتظره‌ای رخ داده است!';
  const rate_limit_text = 'تعداد درخواست‌ها بیش از حد مجاز است؛ کمی صبر کنید.';

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: API_BASE_URL, useValue: '/api' },
      ],
    });
    handler = TestBed.inject(HttpClientHandler);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    http.verify();
    localStorage.clear();
  });

  it('prefixes the configured base path to every request', async () => {
    const result_promise = firstValueFrom(handler.get('/account/get-user'));
    const request = http.expectOne(req =>
      req.method === 'GET' && req.url === '/api/account/get-user'
    );
    request.flush({ code: 200, data: {} }, { status: 200, statusText: 'OK' });

    const result = await result_promise;
    expect(result.code).toBe(200);
  });

  it('maps result codes to status levels (L6)', async () => {
    const cases: [number, ResultStatus][] = [
      [100, ResultStatus.info],
      [204, ResultStatus.success],
      [302, ResultStatus.warning],
      [404, ResultStatus.error],
      [500, ResultStatus.serverFatal],
      [600, ResultStatus.uiFatal],
    ];

    for (const [code, expected] of cases) {
      const result_promise = firstValueFrom(handler.get('/probe'));
      http.expectOne('/api/probe').flush(
        { code, message: 'x' },
        { status: 200, statusText: 'OK' },
      );

      const result = await result_promise;
      expect(result.status()).withContext(`code ${code}`).toBe(expected);
    }
  });

  it('falls back to the HTTP status when the body carries no code', async () => {
    const result_promise = firstValueFrom(handler.get('/probe'));
    http.expectOne('/api/probe').flush(
      { message: 'not found' } as object,
      { status: 404, statusText: 'Not Found' },
    );

    const result = await result_promise;
    expect(result.code).toBe(404);
    expect(result.status()).toBe(ResultStatus.error);
  });

  it('escalates a 2xx body delivered over a failing http response to uiFatal', async () => {
    const result_promise = firstValueFrom(handler.get('/probe'));
    http.expectOne('/api/probe').flush(
      { code: 200, message: 'broken proxy' },
      { status: 502, statusText: 'Bad Gateway' },
    );

    const result = await result_promise;
    expect(result.code).toBe(600);
    expect(result.status()).toBe(ResultStatus.uiFatal);
  });

  it('sends the bearer token stored in local storage', async () => {
    LocalStorageService.set(['user', 'bearer'], { access_token: 'token-123' });

    const result_promise = firstValueFrom(handler.call('/probe'));
    const request = http.expectOne('/api/probe');
    expect(request.request.headers.get('Authorization')).toBe('Bearer token-123');
    request.flush({ code: 200 }, { status: 200, statusText: 'OK' });

    await result_promise;
  });

  it('omits the authorization header without a stored token', async () => {
    const result_promise = firstValueFrom(handler.call('/probe'));
    const request = http.expectOne('/api/probe');
    expect(request.request.headers.has('Authorization')).toBeFalse();
    request.flush({ code: 200 }, { status: 200, statusText: 'OK' });

    await result_promise;
  });

  it('transport failure (status 0) reports the api.error-transport message as uiFatal', async () => {
    const result_promise = firstValueFrom(handler.call('/probe'));
    http.expectOne('/api/probe').error(new ProgressEvent('network down'), {
      status: 0,
      statusText: '',
    });

    const result = await result_promise;
    expect(result.code).toBe(600);
    expect(result.status()).toBe(ResultStatus.uiFatal);
    expect(result.message).toBe(transport_error_text);
  });

  it('an exception-path 400 with a camelCase body keeps the code and the business message (Docs/32)', async () => {
    const result_promise = firstValueFrom(handler.get('/probe'));
    http.expectOne('/api/probe').flush(
      { code: 400, message: business_error_text },
      { status: 400, statusText: 'Bad Request' },
    );

    const result = await result_promise;
    expect(result.code).toBe(400);
    expect(result.status()).toBe(ResultStatus.error);
    expect(result.message).toBe(business_error_text);
  });

  it('an exception-path 500 with a camelCase body keeps the message (Docs/32)', async () => {
    const result_promise = firstValueFrom(handler.get('/probe'));
    http.expectOne('/api/probe').flush(
      { code: 500, message: server_fatal_text },
      { status: 500, statusText: 'Internal Server Error' },
    );

    const result = await result_promise;
    expect(result.code).toBe(500);
    expect(result.status()).toBe(ResultStatus.serverFatal);
    expect(result.message).toBe(server_fatal_text);
  });

  it('a message-less 429 (rate-limit rejection) reports the friendly rate-limit text (Docs/32)', async () => {
    const result_promise = firstValueFrom(handler.get('/probe'));
    http.expectOne('/api/probe').flush(null, {
      status: 429,
      statusText: 'Too Many Requests',
    });

    const result = await result_promise;
    expect(result.code).toBe(429);
    expect(result.status()).toBe(ResultStatus.error);
    expect(result.message).toBe(rate_limit_text);
  });

  it('an in-band failure code without a message over HTTP 200 gets the api.error fallback', async () => {
    const result_promise = firstValueFrom(handler.get('/probe'));
    http.expectOne('/api/probe').flush(
      { code: 401 },
      { status: 200, statusText: 'OK' },
    );

    const result = await result_promise;
    expect(result.code).toBe(401);
    expect(result.status()).toBe(ResultStatus.error);
    expect(result.message).toBe(error_text);
  });

  it('a success without a message stays message-less', async () => {
    const result_promise = firstValueFrom(handler.get('/probe'));
    http.expectOne('/api/probe').flush(
      { code: 200 },
      { status: 200, statusText: 'OK' },
    );

    const result = await result_promise;
    expect(result.status()).toBe(ResultStatus.success);
    expect(result.message).toBeUndefined();
  });

  it('a message-less 2xx body over a failing http response gets the fallback', async () => {
    const result_promise = firstValueFrom(handler.get('/probe'));
    http.expectOne('/api/probe').flush(
      { code: 200 },
      { status: 502, statusText: 'Bad Gateway' },
    );

    const result = await result_promise;
    expect(result.code).toBe(600);
    expect(result.message).toBe(error_text);
  });

  it('drops null and undefined query params and keeps the rest (M50)', async () => {
    const result_promise = firstValueFrom(
      handler.get('/probe', {
        absent: undefined,
        missing: null,
        zero: 0,
        off: false,
        blank: '',
        tags: ['a', 'b'],
      }),
    );
    const request = http.expectOne(
      req => req.method === 'GET' && req.url === '/api/probe',
    );
    expect(request.request.params.keys()).toEqual(['zero', 'off', 'blank', 'tags']);
    expect(request.request.params.get('zero')).toBe('0');
    expect(request.request.params.get('off')).toBe('false');
    expect(request.request.params.get('blank')).toBe('');
    expect(request.request.params.getAll('tags')).toEqual(['a', 'b']);
    request.flush({ code: 200, data: {} }, { status: 200, statusText: 'OK' });

    await result_promise;
  });

  it('sends no query string when every param is absent (M50)', async () => {
    const result_promise = firstValueFrom(
      handler.get('/probe', { target: undefined, from: undefined }),
    );
    const request = http.expectOne(req => req.urlWithParams === '/api/probe');
    request.flush({ code: 200, data: {} }, { status: 200, statusText: 'OK' });

    await result_promise;
  });

  it('applies the same param rules to delete requests (M50)', async () => {
    const result_promise = firstValueFrom(
      handler.remove('/probe', { target: undefined, id: 7 }),
    );
    const request = http.expectOne(
      req => req.method === 'DELETE' && req.urlWithParams === '/api/probe?id=7',
    );
    request.flush({ code: 200 }, { status: 200, statusText: 'OK' });

    await result_promise;
  });
});
