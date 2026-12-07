insert into Price (State, Title, Caption, Description)
values (1, N'ترافیکی',
        N'به مقدار مشخصی ترافیک (۲۵ گیگ) و تقریبا بدون محدودیت زمانی از vpn استفاده کنید.',
        N'25G ترافیک تک کاربره ۱۵۰ تومن')

-- Docs/35 removed the release-seeded 'website' plan (it is created manually in
-- production now); the scenario purchase flows still need exactly one, so the
-- seed owns its row — the same claims the release seed used to satisfy and the
-- same row PricingPlanRepositoryTest.QuotePath builds for itself.
insert into PricingPlan (GroupId, Name, Title, Description, CalculatorCode, TrafficBase, TrafficCeiling, ConnectionsBase, ConnectionsCeiling)
select Id, 'website', N'ترافیکی', N'بسته ترافیک وب‌سایت',
N'using PhotonBypass.Domain.Plan;

public class Calculator : IPlanCalculator
{
    public PlanQuote Compute(PlanCalcInput input)
    {
		var traffic = input.TrafficBytes;
		var users = input.Users ?? 1;
		var packages = traffic / 1073741824 / 25 ?? 0;

		return new PlanQuote
		{
			Price = 60000 + users * 10000 + (int)packages * 50000,
			Days = checked((short)(60 + (int)packages * 30 - 5 * Fine(users))),
			TrafficBytes = traffic,
			Connections = checked((byte)users),
			Bandwidth = null,
			BandwidthBurst = null,
		};
    }

    static int Fine(int users)
    {
		if (users <= 1) return 0;
		if (users >= 5) return users + 3;
		return (int)(4.5 * users - 3 - users * users / 2.0);
    }
}
', 26843545600, 322122547200, 1, 8
from UserGroup where Code = 'website'

insert into Realm (Name, Title)
values ('Abr01', N'سرور سناریو');

insert into Server (RealmId, IpAddress, Name, DomainName, CapacityBytes, OsType, Features, Config)
select Id
    , '192.168.56.12'
    , 'MK-Scenario'
    , 'scen'
    , 10737418240
    , 1
    , 0x402
    , '{
    "SshConfig": {
        "HostName": "192.168.56.12",
        "Username": "admin",
        "Password": "admin",
        "Port": 22
    },
    "WebApiConfig": {
        "HostName": "192.168.56.12",
        "Username": "admin",
        "Password": "admin",
        "Port": 8728,
        "Ssl": false
    }
}'
from Realm

-- scenario-only admin fixture (Docs/40: Type=4 Admin; password 'admin' —
-- same committed PBKDF2 test-fixture family as the dev appsettings fixtures).
-- production never seeds an admin: DeployCli creates it at deploy time (Docs/19).
-- Docs/22 D9: a panel user is seeded bare — VPN accounts arrive with purchases.
-- Docs/42: the admin gets the default account prefix (= its username).
insert into PanelUser (Username, Password, [Type], AccountPrefix)
values ('admin', '$PBKDF2$v1$210000$o5kj88mA9pISrUSyKVsJqQ==$Ve055Dx3OaviuxbhfnsnGj/hHb3UFWFYTOrIHbYyN88=', 4, 'admin')
