using PhotonBypass.Application.Account.Model;
using PhotonBypass.Application.Vpn.Model;
using PhotonBypass.Result;

namespace PhotonBypass.Application.Vpn;

public interface IVpnApplication
{
    /// <summary>
    /// Every VPN account of the request target (Docs/22 §3.5, Docs/31 D1) —
    /// Deactivated rows included so the switcher offers a revival renewal.
    /// </summary>
    Task<ApiResult<List<UserVpnAccountModel>>> GetAccounts(string? target);

    Task<ApiResult> ChangeVpnPassword(int account_id, string password);

    Task<ApiResult> SendCertEmail(int account_id);

    Task<ApiResult<VpnConfigInfoModel>> GetConfigInfo(int account_id);

    Task<VpnConfigFileModel> DownloadVpnConfig(int account_id);

    Task<ApiResult<TrafficDataModel>> TrafficData(int account_id);
}
