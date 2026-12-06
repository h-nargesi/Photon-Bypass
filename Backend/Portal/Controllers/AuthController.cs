using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.IdentityModel.Tokens;
using PhotonBypass.Application.Account.Model;
using PhotonBypass.Application.Authentication;
using PhotonBypass.Domain;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Portal.Basical;
using PhotonBypass.Portal.Basical.Captcha;
using PhotonBypass.Portal.Requests;
using PhotonBypass.Result;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;

namespace PhotonBypass.Portal.Controllers;

[ApiController]
[Route("/api/[controller]")]
public class AuthController(
    IAuthApplication application,
    IJobContext job,
    Lazy<IAccessService> access,
    ICaptchaService captcha) :
    ResultHandlerController(job, access)
{
    private Lazy<IAccessService> AccessSrv { get; } = access;

    [HttpPost("token")]
    [RequireCaptcha]
    [EnableRateLimiting(ServiceFactory.AuthRateLimitPolicy)]
    public async Task<ApiResult> Login([FromBody] TokenRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Username))
        {
            return BadRequestApiResult(message: "نام کاربری خالی است!");
        }

        if (string.IsNullOrWhiteSpace(request.Password))
        {
            return BadRequestApiResult(message: "کلمه عبور خالی است!");
        }

        var result = await application.CheckUserPassword(request.Username, request.Password);

        if (result is not { Code: < 300, Data: not null }) return SafeApiResult(result);

        var token = GenerateToken(result.Data);

        AccessSrv.Value.LoginEvent(result.Data.Username, result.Data.Type, [.. result.Data.TargetArea.Keys],
            [.. result.Data.Accounts.Select(account => account.Id)]);

        return new ApiResult<object>
        {
            Code = result.Code,
            Message = result.Message,
            Developer = result.Developer,
            Data = new
            {
                access_token = token,
                token_type = "Bearer",
                expires_in = 3600
            }
        };
    }

    /// <summary>Fresh single-use captcha; unauthenticated by design but CPU-guarded.</summary>
    [HttpGet("captcha")]
    [EnableRateLimiting(ServiceFactory.CaptchaRateLimitPolicy)]
    public ApiResult<CaptchaResult> Captcha()
    {
        return new ApiResult<CaptchaResult>
        {
            Code = 200,
            Data = captcha.New(),
        };
    }

    [HttpPost("forget-pass")]
    [RequireCaptcha]
    [EnableRateLimiting(ServiceFactory.ForgetRateLimitPolicy)]
    public async Task<ApiResult> ForgetPassword([FromBody] ResetPasswordRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.EmailMobile))
        {
            return BadRequestApiResult(message: "ایمیل/موبایل خالی است!");
        }

        var result = await application.ForgetPassword(request.EmailMobile);

        return SafeApiResult(result);
    }

    [HttpPost("reset-pass")]
    [RequireCaptcha]
    [EnableRateLimiting(ServiceFactory.ResetRateLimitPolicy)]
    public async Task<ApiResult> ResetPassword([FromBody] ChangePasswordRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Token))
        {
            return BadRequestApiResult(message: "کد خالی است!");
        }

        if (string.IsNullOrWhiteSpace(request.Password))
        {
            return BadRequestApiResult(message: "کلمه عبور خالی است!");
        }

        var result = await application.ResetPassword(request.Token, request.Password);

        return SafeApiResult(result);
    }

    [HttpPost("register")]
    [RequireCaptcha]
    [EnableRateLimiting(ServiceFactory.RegisterRateLimitPolicy)]
    public async Task<ApiResult> Register([FromBody] RegisterModel context)
    {
        if (string.IsNullOrWhiteSpace(context.Username))
        {
            return BadRequestApiResult(message: "نام کاربری خالی است!");
        }

        if (string.IsNullOrWhiteSpace(context.Password))
        {
            return BadRequestApiResult(message: "کلمه عبور خالی است!");
        }

        var result = await application.Register(context);

        return SafeApiResult(result);
    }

    private static string GenerateToken(UserModel user)
    {
        var creds = new SigningCredentials(IdentityHelper.Key, SecurityAlgorithms.HmacSha512Signature);

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.UniqueName, user.Username),
            new(JwtRegisteredClaimNames.Name, user.Fullname ?? string.Empty),
            // Docs/40: the role claim carries the ladder value; a Manager or
            // Admin Type satisfies the Manager/Admin policies one-to-one
            new(ClaimTypes.Role, user.Type.ToString()),
        };

        var token = new JwtSecurityToken(
            issuer: IdentityHelper.Issuer,
            audience: IdentityHelper.Issuer,
            expires: DateTime.Now.AddHours(1),
            claims: claims,
            signingCredentials: creds
        );

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}