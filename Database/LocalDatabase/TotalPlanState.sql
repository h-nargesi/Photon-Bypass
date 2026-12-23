USE FastBypass;
GO

CREATE OR ALTER VIEW TotalPlanState AS

-- Docs/22 §2: the plan-state universe is keyed by VpnAccount — the stacking
-- windows, the traffic bands and the Id in the result are all per account;
-- RealmId/UserId/Status join in from VpnAccount (never NULL).

SELECT va.Id
	, va.UserId
	, va.Status
	, va.Username
	, va.RealmId
    , pl.Created
    -- Plan Info
    -- RenewalId: the latest renewal's own Id, NULL for an account without a renewal.
    -- It is the only "has a plan" signal: every plan column is nullable (NULL = unlimited).
    , pl.RenewalId
    , pl.RowNumber
    , pl.SimultaneousUser
    , pl.TrafficLimit
    , pl.TimeLimitInDays
    , pl.RateLimitInMeg
    , pl.RateLimitBurstInMeg
    -- First-auth lifecycle (Docs/39): FirstAuth of the latest renewal;
    -- ActivationDate NULL = the activation is still pending.
    , pl.FirstAuth
    , pl.ActivationDate
	-- Last Usage Info
    , pl.LastConnectTime
    , pl.TrafficUsed
    -- Remains
    , pl.ExpirationDate
    , pl.TrafficLeft
FROM VpnAccount va
LEFT JOIN (
    SELECT rn.VpnAccountId
        , rn.RowNumber
        , rn.Id AS RenewalId
        , rn.Created
        -- Plan Info
        , rn.SimultaneousUser
        , rn.TrafficLimit
        , rn.TimeLimitInDays
        , rn.RateLimitInMeg
        , rn.RateLimitBurstInMeg
        , rn.FirstAuth
        , rn.ActivationDate
        -- Last Usage Info
        , td.LastConnectTime
        , td.TotalTrafficUsed AS TrafficUsed
        , ROW_NUMBER() OVER(PARTITION BY rn.VpnAccountId, rn.Id ORDER BY td.TotalTrafficUsed DESC) AS TopTrafficData
        -- Remains
        , rn.ExpirationDate
        -- Docs/50 §5.3: the latest renewal (RowNumber = 1) reads its remaining
        -- traffic from the account's TOTAL usage. A NULL band match — usage still
        -- sitting in an earlier renewal's band, or no usage row at all — used to
        -- yield a NULL TrafficLeft that every reader treated as unlimited. NULL
        -- remains unlimited: a NULL TrafficLimit makes the range end NULL.
        -- Older renewals keep the per-band value (the usage of their own window).
        , CASE WHEN rn.RowNumber = 1
               THEN rn.TrafficLimitRangeEnd - ISNULL(td.TotalTrafficUsed, 0)
               ELSE rn.TrafficLimitRangeEnd - td.TotalTrafficUsed
          END AS TrafficLeft
    FROM (
        SELECT rn.Id
            , rn.VpnAccountId
            , rn.RowNumber
            , rn.SimultaneousUser
            , rn.TrafficLimit
            , rn.TimeLimitInDays
            , rn.RateLimitInMeg
            , rn.RateLimitBurstInMeg
            , rn.TrafficLimitRangeStart
            , rn.TrafficLimit + rn.TrafficLimitRangeStart AS TrafficLimitRangeEnd
            , rn.ExpirationDate
            , rn.FirstAuth
            , rn.ActivationDate
            , rn.Created
        FROM (
            SELECT rn.Id
                , rn.VpnAccountId
                -- 1 = latest renewal (same convention as RenewalRepository.GetLatestByAccountIds / TrafficDataRepository.GetLastNasId); the one-row-per-account view keeps RowNumber = 1.
                , ROW_NUMBER() OVER(PARTITION BY rn.VpnAccountId ORDER BY rn.Id DESC) AS RowNumber
                , rn.SimultaneousUser
                , rn.TrafficLimit
                , rn.TimeLimitInDays
                , rn.RateLimitInMeg
                , rn.RateLimitBurstInMeg
                , ISNULL(SUM(TrafficLimit) OVER(PARTITION BY rn.VpnAccountId ORDER BY rn.Id 
                                                ROWS BETWEEN UNBOUNDED PRECEDING AND 1 PRECEDING), 0) AS TrafficLimitRangeStart
                -- D16: stacked expiry, frozen once at purchase by PlanApplication —
                -- no longer derived here from Created + TimeLimitInDays.
                , rn.ExpirationDate
                , rn.FirstAuth
                , rn.ActivationDate
                , rn.Created
            FROM Renewal rn
        ) rn
    ) rn
    LEFT JOIN (
        SELECT td.VpnAccountId
            , td.DataIn + td.DataOut + td.CumulativeTrafficUsed AS TotalTrafficUsed
            , td.CumulativeTrafficUsed
            , td.LastConnectTime
            , td.LastRowNumber
        FROM (
            SELECT td.VpnAccountId
                , td.DataIn
                , td.DataOut
                , ISNULL(SUM(DataIn + DataOut) OVER(PARTITION BY td.VpnAccountId ORDER BY td.Id 
                                                    ROWS BETWEEN UNBOUNDED PRECEDING AND 1 PRECEDING), 0) AS CumulativeTrafficUsed
                , MAX(CASE WHEN td.DataIn + td.DataOut > 0 THEN td.StartSession END) OVER(PARTITION BY td.VpnAccountId) AS LastConnectTime
                -- 1 = the account's newest usage row (same Id-order convention as
                -- the cumulative window above)
                , ROW_NUMBER() OVER(PARTITION BY td.VpnAccountId ORDER BY td.Id DESC) AS LastRowNumber
            FROM TrafficData td
        ) td
    ) td
    ON td.VpnAccountId = rn.VpnAccountId
       AND (
            (td.CumulativeTrafficUsed >= rn.TrafficLimitRangeStart AND td.CumulativeTrafficUsed < rn.TrafficLimitRangeEnd)
            -- Docs/50 §5.3: the account's newest usage row always joins the latest
            -- renewal too, so its remaining traffic is derived from the real total
            OR (rn.RowNumber = 1 AND td.LastRowNumber = 1)
       )
) pl ON pl.VpnAccountId = va.Id
WHERE ISNULL(pl.TopTrafficData, 1) = 1
