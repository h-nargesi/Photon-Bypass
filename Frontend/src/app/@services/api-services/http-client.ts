import { HttpClient, HttpParams, HttpResponse } from '@angular/common/http';
import { Inject, Injectable } from '@angular/core';
import { Observable, of } from 'rxjs';
import { catchError, map, tap } from 'rxjs/operators';
import {
  ApiResult,
  ApiResultData,
  ApiResultStatus,
  MessageMethod,
  ResultStatus,
} from '../../@models';
import { LocalStorageService } from '../local-storage/local-storage-service';
import { TranslationService } from '../translation/translation-service';
import { FakeDataService } from './fake-data';
import { ApiParam } from './models/api-param-type';
import { API_BASE_URL } from './models/app-base-path';

@Injectable({ providedIn: 'root' })
export class HttpClientHandler {
  constructor(
    @Inject(API_BASE_URL)
    private readonly base_path: string,
    private readonly api: HttpClient,
    private readonly fake: FakeDataService
  ) {}

  public call(url: string, params?: ApiParam): Observable<ApiResult> {
    url = this.base_path + url;
    const headers = this.getHeader();
    return this.api
      .get<ApiResult>(url, { params: this.toParams(params), observe: 'response', headers })
      .pipe(map(this.processResponse))
      .pipe(catchError(this.errorHandler));
  }

  public get<M>(url: string, params?: ApiParam): Observable<ApiResultData<M>> {
    url = this.base_path + url;
    const headers = this.getHeader();
    return this.api
      .get<ApiResultData<M>>(url, { params: this.toParams(params), observe: 'response', headers })
      .pipe(map(this.processResponse))
      .pipe(catchError(this.errorHandler));
  }

  public download(url: string, params?: ApiParam): Observable<HttpResponse<Blob>> {
    url = this.base_path + url;
    const headers = this.getHeader();
    return this.api.get(url, {
      params: this.toParams(params),
      observe: 'response',
      headers,
      responseType: 'blob',
    });
  }

  public job(url: string, body: any | null, headers?: Record<string, string>): Observable<ApiResult> {
    url = this.base_path + url;
    const http_headers = this.getHeader(headers);
    return this.api
      .post<ApiResult>(url, body, { observe: 'response', headers: http_headers })
      .pipe(map(this.processResponse))
      .pipe(catchError(this.errorHandler));
  }

  public remove(url: string, params?: ApiParam): Observable<ApiResult> {
    url = this.base_path + url;
    const headers = this.getHeader();
    return this.api
      .delete<ApiResult>(url, { params: this.toParams(params), observe: 'response', headers })
      .pipe(map(this.processResponse))
      .pipe(catchError(this.errorHandler));
  }

  public post<M>(url: string, body: any | null): Observable<ApiResultData<M>> {
    url = this.base_path + url;
    const headers = this.getHeader();
    return this.api
      .post<ApiResultData<M>>(url, body, { observe: 'response', headers })
      .pipe(map(this.processResponse))
      .pipe(catchError(this.errorHandler));
  }

  public authorization(url: string, body: any | null, headers?: Record<string, string>): Observable<ApiResult> {
    url = this.base_path + url;
    return this.api
      .post<ApiResultData<string>>(url, body, {
        observe: 'response',
        headers: this.getHeader(headers),
      })
      .pipe(
        tap((response) => {
          if (response.body && response.body.data && response.body.code < 300) {
            const token = response.body.data as string;
            if (token) {
              LocalStorageService.set(['user', 'bearer'], token);
            }
          }

          return response;
        })
      )
      .pipe(map(this.processResponse))
      .pipe(catchError(this.errorHandler));
  }

  private getHeader(extra?: Record<string, string>): Record<string, string | string[]> | undefined {
    const headers: Record<string, string | string[]> = { ...(extra ?? {}) };

    const token = LocalStorageService.get(['user', 'bearer']);
    if (token) headers['Authorization'] = 'Bearer ' + token.access_token;

    return Object.keys(headers).length ? headers : undefined;
  }

  private toParams(params?: ApiParam): HttpParams | undefined {
    if (!params) return undefined;

    let result = new HttpParams();
    for (const [key, value] of Object.entries(params)) {
      if (value === undefined || value === null) continue;
      if (typeof value === 'object') {
        for (const item of value) {
          result = result.append(key, item);
        }
      } else {
        result = result.set(key, value);
      }
    }

    return result.keys().length ? result : undefined;
  }

  protected errorHandler(error: any): Observable<ApiResult> {
    const transport_failure =
      error?.status === 0 || (error?.status == null && !error?.error);
    const error_object: ApiResult = HttpClientHandler.setStatusFunction({
      code: error?.error?.code ?? error.status ?? 600,
      message:
        error?.error?.message ??
        TranslationService.translate(
          HttpClientHandler.fallbackMessageKey(error, transport_failure)
        ),
      developer: error,
      method: MessageMethod.toaster,
    } as ApiResult);

    if (error_object.code < 400) error_object.code = 600;
    return of(error_object);
  }

  private static fallbackMessageKey(error: any, transport_failure: boolean): string {
    if (transport_failure) return 'api.error-transport';
    if (error?.status === 429) return 'api.error-rate-limit';
    return 'api.error';
  }

  private processResponse(response: HttpResponse<ApiResult>): ApiResult {
    const result = HttpClientHandler.setStatusFunction(
      response.body ?? ({} as ApiResult)
    );

    if (!result.code) {
      result.code = response.status;
    }

    if (!response.ok || result.status() >= ResultStatus.warning) {
      if (!result.message) {
        result.message = TranslationService.translate('api.error');
      }

      if (!response.ok && result.code < 300) {
        result.code = 600 + (result.code % 100);
      }
    }

    if (!result.developer) {
      result.developer = response.statusText;
    }

    return result;
  }

  private static setStatusFunction(result: ApiResult): ApiResult {
    return Object.assign({}, result, {
      status: function (): ResultStatus {
        if (this.code >= 600) return ResultStatus.uiFatal;
        else if (this.code >= 500) return ResultStatus.serverFatal;
        else if (this.code >= 400) return ResultStatus.error;
        else if (this.code >= 300) return ResultStatus.warning;
        else if (this.code >= 200) return ResultStatus.success;
        else return ResultStatus.info;
      },
    } as ApiResultStatus);
  }
}
