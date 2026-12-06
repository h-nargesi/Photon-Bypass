USE FastBypass;
GO

CREATE OR ALTER VIEW PlanState AS

-- One row per VpnAccount: the latest renewal (TotalPlanState.RowNumber = 1); an account without a renewal is still listed, with NULL plan columns.
SELECT Id
	, UserId
	, Status
	, Username
	, RealmId
    , Created
    -- Plan Info (Latest State)
    -- RenewalId: NULL = the account has no renewal (Docs/29 — NULL plan values mean unlimited).
    , RenewalId
    , SimultaneousUser
    , TrafficLimit
    , TimeLimitInDays
    , RateLimitInMeg
    , RateLimitBurstInMeg
    -- First-auth lifecycle (Docs/39): ActivationDate NULL = activation pending.
    , FirstAuth
    , ActivationDate
	-- Last Usage Info
    , LastConnectTime
    , TrafficUsed
    -- Remains
    , ExpirationDate
    , TrafficLeft
FROM TotalPlanState
WHERE ISNULL(RowNumber, 1) = 1
