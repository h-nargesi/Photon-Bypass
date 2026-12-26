import { HttpHeaders, HttpParams, HttpResponse } from '@angular/common/http';
import { Injectable } from '@angular/core';
import { from, Observable } from 'rxjs';
import {
  ApiResult,
  ApiResultData,
  ConnectionState,
  ConnectionStateModel,
  EstimateResult,
  EventCategory,
  EventType,
  FullUserModel,
  HistoryRecord,
  PaymentInvoice,
  PlanInfo,
  PriceModel,
  RenewalResult,
  Target,
  TrafficData,
  TrafficDataModel,
  UserModel,
  PlanState,
} from '../../@models';
import { LocalStorageService } from '../local-storage/local-storage-service';

@Injectable({ providedIn: 'root' })
export class FakeDataService {
  public static readonly UseAPI: boolean = false;

  public get<M>(
    url: string,
    options: {
      headers?: HttpHeaders | Record<string, string | string[]>;
      observe: 'response';
      params?:
        | HttpParams
        | Record<
            string,
            string | number | boolean | ReadonlyArray<string | number | boolean>
          >;
    }
  ): Observable<HttpResponse<ApiResultData<M>>> {
    return this.makeResult<ApiResult>(url, options?.params);
  }

  public post<M>(
    url: string,
    body: any | null,
    options: {
      headers?: HttpHeaders | Record<string, string | string[]>;
      observe: 'response';
      params?:
        | HttpParams
        | Record<
            string,
            string | number | boolean | ReadonlyArray<string | number | boolean>
          >;
    }
  ): Observable<HttpResponse<ApiResultData<M>>> {
    return this.makeResult<ApiResult>(url, body);
  }

  private makeResult<M>(
    url: string,
    data: any | null
  ): Observable<HttpResponse<M>> {
    switch (url) {
      // BASIC
      case 'api/basics/prices':
        return this.api_basics_prices() as Observable<HttpResponse<M>>;
      // AUTH
      case 'api/auth/token':
        return this.api_auth_token(data) as Observable<HttpResponse<M>>;
      case 'api/auth/logout':
        return this.api_auth_logout() as Observable<HttpResponse<M>>;
      case 'api/auth/register':
        return this.api_auth_register() as Observable<HttpResponse<M>>;
      case 'api/auth/check':
        return this.api_auth_check() as Observable<HttpResponse<M>>;
      case 'api/auth/change':
        return this.api_auth_change() as Observable<HttpResponse<M>>;
      case 'api/auth/reset':
        return this.api_auth_reset() as Observable<HttpResponse<M>>;
      // ACCOUNT
      case 'api/account/get-user':
        return this.api_account_get_user() as Observable<HttpResponse<M>>;
      case 'api/account/change-ovpn':
        return this.api_account_change_ovpn() as Observable<HttpResponse<M>>;
      case 'api/account/send-cert-email':
        return this.api_account_get_cert_email() as Observable<HttpResponse<M>>;
      case 'api/account/full-info':
        return this.api_account_full_info() as Observable<HttpResponse<M>>;
      case 'api/account/history':
        return this.api_account_history(data) as Observable<HttpResponse<M>>;
      case 'api/account/edit-user':
        return this.api_account_edit() as Observable<HttpResponse<M>>;
      // CONNECTION
      case 'api/connection/current-con-state':
        return this.api_con_current_state() as Observable<HttpResponse<M>>;
      case 'api/connection/close-con':
        return this.api_con_close_con() as Observable<HttpResponse<M>>;
      // PLAN
      case 'api/plan/plan-state':
        return this.api_plan_state() as Observable<HttpResponse<M>>;
      case 'api/plan/plan-info':
        return this.api_plan_info() as Observable<HttpResponse<M>>;
      case 'api/plan/estimate':
        return this.api_plan_estimate() as Observable<HttpResponse<M>>;
      case 'api/plan/renewal':
        return this.api_plan_renewal() as Observable<HttpResponse<M>>;
      // BILLING
      case 'api/billing/pay':
        return this.api_billing_pay() as Observable<HttpResponse<M>>;
      case 'api/billing/get-invoice':
        return this.api_billing_get_invoice() as Observable<HttpResponse<M>>;
      case 'api/billing/settle-wallet':
        return this.api_billing_settle_wallet() as Observable<HttpResponse<M>>;
      case 'api/billing/register-receipt':
        return this.api_billing_register_receipt() as Observable<HttpResponse<M>>;
      // VPN
      case 'api/vpn/traffic-data':
        return this.api_vpn_traffic_data() as Observable<HttpResponse<M>>;
    }

    return wait({ code: 500, message: `'${url}' not found!` }) as Observable<
      HttpResponse<M>
    >;
  }

  private api_basics_prices(): Observable<
    HttpResponse<ApiResultData<PriceModel[]>>
  > {
    return wait({
      code: 200,
      data: [
        // {
        //   title: 'ماهانه',
        //   caption:
        //     'در بازه محدود (ماهانه) و تقریبا بدون محدودیت ترافیکی، از vpn استفاده کنید.',
        //   description: [
        //     'تک کاربره هر ماه ۱۹۰ تومن',
        //     'دو کاربره هر ماه ۳۴۰ تومن',
        //     'سه کاربره هر ماه ۴۶۰ تومن',
        //     'کاربرهای بیشتر به ازای هر کاربر ۱۰۰ تومن اضافه می‌شود',
        //   ],
        // },
        {
          title: 'ترافیکی',
          caption:
            'به مقدار مشخصی ترافیک (۲۵ گیگ) و تقریبا بدون محدودیت زمانی از vpn استفاده کنید.',
          description: [
            '25G ترافیک تک کاربره ۱۵۰ تومن',
            'هر 25G ترافیک بیشتر ۸۰ تومن',
            'هر کاربر بیشتر ۲۰ تومن',
          ],
        },
      ],
    } as ApiResultData<PriceModel[]>);
  }

  private api_auth_token(data: any): Observable<HttpResponse<ApiResult>> {
    LocalStorageService.set(['user', 'bearer'], 'token');
    if (data.password !== 'password') {
      return wait({
        code: 401,
        message: 'نام کاربری یا کلمه عبور اشتباه است.',
      } as ApiResult);
    } else {
      return wait({ code: 200, message: 'شما وارد شدید.' } as ApiResult);
    }
  }

  private api_auth_logout(): Observable<HttpResponse<ApiResult>> {
    LocalStorageService.set(['user', 'bearer'], undefined);
    return wait({ code: 200 } as ApiResult);
  }

  private api_auth_register(): Observable<HttpResponse<ApiResult>> {
    return wait({
      code: 200,
      message: 'کاربر با موفقیت ساخته شد.',
    } as ApiResult);
  }

  private api_auth_check(): Observable<HttpResponse<ApiResult>> {
    const bearer = LocalStorageService.get(['user', 'bearer']);
    if (bearer) {
      return wait({ code: 200 } as ApiResult, 1, 1);
    }

    return wait({ code: 401 } as ApiResult, 1, 1);
  }

  private api_auth_change(): Observable<HttpResponse<ApiResult>> {
    return wait({ code: 200, message: 'پسورد شما تغییر کرد.' } as ApiResult);
  }

  private api_auth_reset(): Observable<HttpResponse<ApiResult>> {
    return wait({
      code: 200,
      message: 'ایمیل بازیابس کلمه عبور برای شما ارسال شد.',
    } as ApiResult);
  }

  private api_account_change_ovpn(): Observable<HttpResponse<ApiResult>> {
    return wait({
      code: 200,
      message: 'پسورد وی‌پی‌ان شما تغییر کرد.',
    } as ApiResult);
  }

  private api_account_get_user(): Observable<
    HttpResponse<ApiResultData<UserModel>>
  > {
    const bearer = LocalStorageService.get(['user', 'bearer']);
    if (bearer) {
      const subuser: { [username: string]: Target } = {};

      for (const user of SUB_USERS) {
        subuser[user.username] = user;
      }

      return wait({
        code: 200,
        data: {
          username: 'hamed@na',
          fullname: 'حامد نرگسی',
          email: 'hamed.nargesi.jar@gmail.com',
          balance: 320,
          targetArea: subuser,
        },
      } as ApiResultData<UserModel>);
    }

    return wait({ code: 401 } as ApiResultData<UserModel>);
  }

  private api_account_get_cert_email(): Observable<HttpResponse<ApiResult>> {
    return wait(
      { code: 200, message: 'ایمیل با موفقیت ارسال شد.' } as ApiResult,
      4000
    );
  }

  private api_vpn_traffic_data(): Observable<
    HttpResponse<ApiResultData<TrafficDataModel>>
  > {
    const data: TrafficDataModel = {
      title: 'ترافیک یک ماه گذشته',
      collections: [],
      labels: [
        'January',
        'February',
        'March',
        'April',
        'May',
        'June',
        'July',
        'August',
        'September',
        'October',
        'November',
        'December',
      ],
      tooltipLabels: [
        '01 January',
        '02 February',
        '03 March',
        '04 April',
        '05 May',
        '06 June',
        '07 July',
        '08 August',
        '09 September',
        '10 October',
        '11 November',
        '12 December',
      ],
    };

    const upload: TrafficData = {
      title: 'Upload',
      data: [],
    };
    for (let i = 0; i < data.labels.length; i++) {
      upload.data.push(random(50, 240));
    }

    const download: TrafficData = {
      title: 'Download',
      data: [],
    };
    for (let i = 0; i < data.labels.length; i++) {
      download.data.push(random(20, 160));
    }

    const total: TrafficData = {
      title: 'Total',
      data: [],
    };
    let sum: number = 0;
    for (let i = 0; i < data.labels.length; i++) {
      sum += upload.data[i] + download.data[i];
      total.data.push(upload.data[i] + download.data[i]);
    }

    const average: TrafficData = {
      title: 'Average',
      data: [],
    };
    sum = sum / data.labels.length;
    for (let i = 0; i < data.labels.length; i++) {
      average.data.push(sum);
    }

    data.collections.push(upload);
    data.collections.push(download);
    data.collections.push(total);
    data.collections.push(average);

    return wait({ code: 200, data } as ApiResultData<TrafficDataModel>, 2000);
  }

  private api_account_full_info(): Observable<
    HttpResponse<ApiResultData<FullUserModel>>
  > {
    return wait(
      {
        code: 200,
        data: {
          username: 'hamed@aw',
          email: 'hamed.nargesi@gmail.com',
          emailValid: false,
          mobile: '+989125157305',
          mobileValid: true,
          firstname: 'حامد',
          lastname: 'نرگسی',
        },
      } as ApiResultData<FullUserModel>,
      200,
      300
    );
  }

  private api_account_edit(): Observable<HttpResponse<ApiResult>> {
    return wait({ code: 200, message: 'کاربر ویرایش شد.' } as ApiResult);
  }

  private api_account_history(
    data: any
  ): Observable<HttpResponse<ApiResultData<HistoryRecord[]>>> {
    if (data.to) data.to = (Math.floor(data.to / 86400000) + 1) * 86400000;
    if (data.from) data.from = Math.floor(data.from / 86400000) * 86400000;

    const result = Array.from({ length: 100 }, (_, k) =>
      createNewRecord(k)
    ).filter(
      (x) =>
        (!data.from || data.from <= x.eventTime) &&
        (!data.to || data.to > x.eventTime)
    );

    return wait({ code: 200, data: result } as ApiResultData<HistoryRecord[]>);
  }

  private api_con_current_state(): Observable<
    HttpResponse<ApiResultData<ConnectionStateModel[]>>
  > {
    var data = [
      {
        duration: 534,
        state: ConnectionState.Up,
        server: '192.168.10.20',
        sessionId: 'aasr3452',
      } as ConnectionStateModel,
      {
        duration: 325,
        state: ConnectionState.Up,
        server: '192.168.10.20',
        sessionId: 'aasr3452',
      } as ConnectionStateModel,
      {
        duration: 224,
        state: ConnectionState.Down,
        server: '192.168.10.20',
        sessionId: 'aasr3452',
      } as ConnectionStateModel,
      {
        duration: 16,
        state: ConnectionState.Up,
        server: '192.168.10.20',
        sessionId: 'aasr3452',
      } as ConnectionStateModel,
    ];
    return wait({
      code: 200,
      data,
    } as ApiResultData<ConnectionStateModel[]>);
  }

  private api_con_close_con(): Observable<HttpResponse<ApiResult>> {
    return wait({ code: 200, message: 'کانکشن بسته شد.' } as ApiResult);
  }

  private api_plan_state(): Observable<
    HttpResponse<ApiResultData<PlanState>>
  > {
    const value = 1 + Math.floor(Math.random() * 100);
    return wait({
      code: 200,
      data: {
        remainsTitle: `${value} گیگ باقی مانده`,
        remainsTimePercent: value,
        remainsTrafficPercent: value,
        simultaneousUserCount: 1 + Math.floor(Math.random() * 5),
        // Docs/50 D3: the dev payload shows a queue summary line
        queueTitle: '2 پلن در صف و 60 روز و 50 گیگابایت — حداکثر تا ۱۴۰۵/۱۰/۱۰',
      },
    } as ApiResultData<PlanState>);
  }

  private api_plan_info(): Observable<HttpResponse<ApiResultData<PlanInfo>>> {
    const gigabytes =
      (1 + Math.floor(Math.random() * 5)) * 25;
    const days =
      (1 + Math.floor(Math.random() * 5)) * 30;
    return wait({
      code: 200,
      data: {
        target: '',
        days: days,
        gigabytes: gigabytes,
        simultaneousUserCount: 1 + Math.floor(Math.random() * 5),
        kind: 'usermanager',
        supportsOvpnCert: true,
        supportsPasswordChange: true,
      },
    } as ApiResultData<PlanInfo>);
  }

  private api_plan_estimate(): Observable<HttpResponse<ApiResultData<EstimateResult>>> {
    return wait({
      code: 200,
      data: {
        price: Math.floor(Math.random() * 100),
        days: Math.floor(Math.random() * 6) * 30,
      } as EstimateResult,
    } as ApiResultData<EstimateResult>);
  }

  private api_plan_renewal(): Observable<
    HttpResponse<ApiResultData<RenewalResult>>
  > {
    return wait({
      code: 200,
      message: 'فاکتور تمدید صادر شد.',
      data: {
        currentPrice: Math.floor(150 + Math.random() * 300),
        invoiceCode: 10001,
      },
    } as ApiResultData<RenewalResult>);
  }

  private api_billing_pay(): Observable<
    HttpResponse<ApiResultData<number>>
  > {
    return wait({
      code: 200,
      data: 10002,
    } as ApiResultData<number>);
  }

  private api_billing_get_invoice(): Observable<
    HttpResponse<ApiResultData<PaymentInvoice>>
  > {
    const invoice: PaymentInvoice = {
      code: 10002,
      kind: 2,
      status: 0,
      totalPrice: 2540,
      walletDeduction: 540,
      payable: 2000,
      walletBalance: 540,
      allowWallet: false,
      hasReceipt: false,
      items: [
        {
          title: 'پلن ۵۰ گیگی و ۱۲۰ روزه و ۲ کاربره',
          value: 2540,
        },
        {
          title: 'کسر کیف پول',
          value: -540,
        },
      ],
      cardInfo: [
        {
          bankName: 'بانک نمونه',
          cardNumber: '0000-0000-0000-0000',
          holderName: 'شرکت نمونه',
        },
      ],
    };

    return wait({
      code: 200,
      data: invoice,
    } as ApiResultData<PaymentInvoice>);
  }

  private api_billing_settle_wallet(): Observable<HttpResponse<ApiResult>> {
    return wait({
      code: 200,
      message: 'فاکتور از کیف پول تسویه شد.',
    } as ApiResult);
  }

  private api_billing_register_receipt(): Observable<
    HttpResponse<ApiResult>
  > {
    return wait({
      code: 200,
      message: 'رسید ثبت شد و در انتظار تایید است.',
    } as ApiResult);
  }
}

function random(min: number, max: number) {
  return Math.floor(Math.random() * (max - min + 1) + min);
}

const wait = <M>(
  result: M,
  min: number = 200,
  length: number = 2000
): Observable<HttpResponse<M>> => {
  return from(
    new Promise<HttpResponse<M>>((resolve) => {
      setTimeout(() => {
        return resolve({
          ok: true,
          status: 200,
          body: result,
        } as HttpResponse<M>);
      }, Math.floor(Math.random() * (length + 1) + min));
    })
  );
};

function createNewRecord(id: number): HistoryRecord {
  const timeEvent =
    new Date().getTime() - id * 86400000 - Math.random() * 86400000;

  const index = 1 + Math.round(Math.random() * (TITLE.length - 2));
  const title = TITLE[index];

  const unit =
    UNITS[index === 2 || index === 3 ? 0 : index == 4 ? 1 : index == 5 ? 2 : 3];
  let value = undefined;
  if (unit) value = Math.floor(Math.random() * 5000);

  const target =
    SUB_USERS[Math.floor(Math.random() * SUB_USERS.length)].username;

  return {
    id: id,
    target,
    eventTime: timeEvent,
    eventTimeTitle: new Date(timeEvent).toDateString(),
    title: title,
    category: EventCategory.Action, // (EventCategory)(Math.round(Math.random() * (COLORS.length - 1))),
    type: EventType.Success,
    value: value?.toString(),
    description: undefined,
  };
}

const COLORS: string[] = ['success', 'info', 'warning', 'danger'];

const UNITS: (string | undefined)[] = ['تومان', 'گیگابایت', 'روز', undefined];

const TITLE: string[] = [
  'ایجاد حساب کاربری',
  'تغییر پلن',
  'افزایش حساب',
  'کاهش حساب',
  'تمدید پلن',
  'تمدید پلن',
  'تغییر اطلاعات حساب',
  'بستن دستی کانکشن',
  'تغییر کلمه عبور vpn',
  'تغییر کلمه عبور حساب',
  'اعتبار سنجی ایمیل',
  'اعتبار سنجی واتساپ',
  'پیام',
];

const SUB_USERS: Target[] = [
  { username: 'hamed@na', fullname: 'حامد نرگسی', email: 'hamed@gmail.com' },
  { username: 'nargesi@na', fullname: 'نرگسی', email: 'nargesi@gmail.com' },
  { username: 'valipoor@na', fullname: 'ولیپور', email: 'valipoor@gmail.com' },
  { username: 'star@na', fullname: 'ستاره', email: 'star@gmail.com' },
  { username: 'elloni@na', fullname: 'الان', email: 'elloni@gmail.com' },
  { username: 'miloon@na', fullname: 'میلون', email: 'miloon@gmail.com' },
  { username: 'mounth@na', fullname: 'ماه', email: 'mounth@gmail.com' },
];
