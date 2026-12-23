namespace EconomicEvaluation.Client.Services;

using System;
using System.Threading;
using System.Threading.Tasks;
using EconomicEvaluation.Client.ViewModels;

public static class SessionAuthHelper
{
    private static readonly SemaphoreSlim RefreshLock = new(1, 1);

    public static async Task<bool> EnsureSessionAsync(bool forceRefresh, CancellationToken ct)
    {
        if (!forceRefresh && !string.IsNullOrWhiteSpace(UserSession.Token))
            return true;

        await RefreshLock.WaitAsync(ct);
        try
        {
            if (!forceRefresh && !string.IsNullOrWhiteSpace(UserSession.Token))
                return true;

            if (!CredentialStore.Current.TryLoad(out var username, out var password))
                return false;

            var authClient = new AuthClient();
            var loginResult = await authClient.SignInAsync(username, password, rememberMe: true, ct);
            if (!loginResult.IsSuccess || string.IsNullOrWhiteSpace(loginResult.Token))
                return false;

            ApplyLoginResult(username, loginResult);
            return true;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return false;
        }
        finally
        {
            RefreshLock.Release();
        }
    }

    public static void ApplyLoginResult(string username, LoginResult loginResult)
    {
        UserSession.Username = username;
        UserSession.DisplayName = string.IsNullOrWhiteSpace(loginResult.DisplayName) ? username : loginResult.DisplayName!;
        UserSession.Token = loginResult.Token ?? string.Empty;
        UserSession.TotalTokens = loginResult.TotalTokens;
        UserSession.UsedTokens = loginResult.UsedTokens;
        UserSession.RemainingTokens = loginResult.RemainingTokens;
        UserSession.BaseQuota = loginResult.BaseQuota;
        UserSession.TempQuota = loginResult.TempQuota;
        UserSession.NextResetDate = loginResult.NextResetDate;
        UserSession.TempTokensExpiryDate = loginResult.TempTokensExpiryDate;
        UserSession.ServiceEndUtc = loginResult.ServiceEndUtc;
        UserSession.Edition = loginResult.Edition;
        // 同步版本到功能门禁服务，触发 UI 实时刷新
        EditionFeatureService.SetFromLogin(loginResult.Edition);
    }
}
