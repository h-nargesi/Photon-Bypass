import { ComponentFixture, TestBed } from '@angular/core/testing';
import { UserAccountRow, VpnAccountStatus } from '../../@models';
import { UserAccountRowComponent } from './user-account-row.component';

describe('UserAccountRowComponent (IDEAS 5)', () => {
  let fixture: ComponentFixture<UserAccountRowComponent>;

  const account: UserAccountRow = {
    id: 51,
    username: 'sub1',
    realmId: 1,
    realmName: 'R1',
    status: VpnAccountStatus.Blocked,
    created: 1700000000000,
    hasPlan: true,
    simultaneousUser: 2,
    expirationDate: 1893456000000,
    timeLimitInDays: 120,
    trafficLeft: 20,
  };

  beforeEach(async () => {
    await TestBed.configureTestingModule({ imports: [UserAccountRowComponent] }).compileComponents();

    fixture = TestBed.createComponent(UserAccountRowComponent);
    fixture.componentRef.setInput('account', account);
    fixture.detectChanges();
  });

  it('renders the compact line: username, realm and the status badge', () => {
    const element: HTMLElement = fixture.nativeElement;

    expect(element.querySelector('.ltr')!.textContent).toBe('sub1');
    expect(element.querySelector('small')!.textContent).toBe('(R1)');
    expect(element.querySelector('c-badge')!.textContent!.trim()).toBe('مسدود (بدهی)');
  });

  it('exposes only the compact plan entries to its tooltip', () => {
    expect(fixture.componentInstance.entries.map((entry) => entry.key)).toEqual([
      'expiry',
      'traffic-left',
      'simultaneous-users',
    ]);
  });

  it('is focusable so the tooltip answers the keyboard too', () => {
    expect(fixture.nativeElement.querySelector('.account-line')!.getAttribute('tabindex')).toBe('0');
  });

  it('shows the derived «اتمام پلن» badge for an Active account with a spent plan (Docs/31 D2)', () => {
    fixture.componentRef.setInput('account', {
      ...account,
      status: VpnAccountStatus.Active,
      planExhausted: true,
    });
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('c-badge')!.textContent!.trim()).toBe('اتمام پلن');

    // the stored statuses keep their own badge whatever the plan says
    fixture.componentRef.setInput('account', { ...account, status: VpnAccountStatus.Suspended });
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('c-badge')!.textContent!.trim()).toBe('تعلیق VPN');
  });
});
