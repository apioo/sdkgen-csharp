/*
 * SDKgen is a powerful code generator to automatically build client SDKs for your REST API.
 * For the current version and information visit <https://sdkgen.app>
 *
 * Copyright (c) Christoph Kappestein <christoph.kappestein@gmail.com>
 *
 * For the full copyright and license information, please view the LICENSE
 * file that was distributed with this source code.
 */

using System.Collections.Specialized;
using System.Text.Json;
using RestSharp;
using RestSharp.Authenticators;
using Sdkgen.Client.Credentials;
using Sdkgen.Client.Exception.Authenticator;

namespace Sdkgen.Client.Authenticator;

public class OAuth2Authenticator : AuthenticatorBase, IAuthenticator
{
    private const int EXPIRE_THRESHOLD = 60 * 10;

    private readonly Credentials.OAuth2 _credentials;
    private readonly ITokenStore _tokenStore;
    private readonly List<String>? _scopes;

    public OAuth2Authenticator(Credentials.OAuth2 credentials) : base("")
    {
        this._credentials = credentials;
        this._tokenStore = credentials.TokenStore;
        this._scopes = credentials.Scopes;
    }

    protected override async ValueTask<Parameter> GetAuthenticationParameter(string accessToken)
    {
        // the token is requested for every call since it may be expired in the meantime
        return new HeaderParameter(KnownHeaders.Authorization, "Bearer " + await this.GetAccessToken());
    }

    public String BuildRedirectUrl(string redirectUrl, List<string>? scopes, string? state)
    {
        NameValueCollection builder = System.Web.HttpUtility.ParseQueryString(string.Empty);
        builder.Add("response_type", "code");
        builder.Add("client_id", this._credentials.ClientId);

        if (!String.IsNullOrEmpty(redirectUrl))
        {
            builder.Add("redirect_uri", redirectUrl);
        }

        if (scopes != null && scopes.Count > 0)
        {
            builder.Add("scope", String.Join(" ", scopes));
        }
        else if (this._scopes != null && this._scopes.Count > 0)
        {
            builder.Add("scope", String.Join(" ", this._scopes));
        }

        if (!String.IsNullOrEmpty(state))
        {
            builder.Add("state", state);
        }

        UriBuilder uri = new UriBuilder(this._credentials.AuthorizationUrl);
        var query = uri.Query.TrimStart('?');
        uri.Query = query.Length > 0 ? query + "&" + builder : builder.ToString();

        return uri.Uri.AbsoluteUri;
    }

    public async Task<AccessToken> FetchAccessTokenByCode(string code)
    {
        RestRequest request = new RestRequest(this._credentials.TokenUrl, Method.Post);
        request.AddParameter("grant_type", "authorization_code");
        request.AddParameter("code", code);

        return await this.Request(request);
    }

    public async Task<AccessToken> FetchAccessTokenByClientCredentials()
    {
        RestRequest request = new RestRequest(this._credentials.TokenUrl, Method.Post);
        request.AddParameter("grant_type", "client_credentials");

        if (this._scopes != null && this._scopes.Count > 0)
        {
            request.AddParameter("scope", String.Join(" ", this._scopes));
        }

        return await this.Request(request);
    }

    public async Task<AccessToken> FetchAccessTokenByRefresh(string refreshToken)
    {
        RestRequest request = new RestRequest(this._credentials.TokenUrl, Method.Post);
        request.AddParameter("grant_type", "refresh_token");
        request.AddParameter("refresh_token", refreshToken);

        // the server may not issue a new refresh token, in this case we keep the current one
        return await this.Request(request, refreshToken);
    }

    protected async Task<string> GetAccessToken(bool automaticRefresh = true, int expireThreshold = EXPIRE_THRESHOLD)
    {
        long timestamp = DateTimeOffset.Now.ToUnixTimeSeconds();

        AccessToken? accessToken = this._tokenStore.Get();
        if (accessToken is null)
        {
            // a new token is always used, even if it expires soon
            return (await this.FetchAccessTokenByClientCredentials()).Token;
        }

        if (accessToken.GetExpiresInTimestamp() > (timestamp + expireThreshold))
        {
            return accessToken.Token;
        }

        if (automaticRefresh && !String.IsNullOrEmpty(accessToken.RefreshToken))
        {
            accessToken = await this.FetchAccessTokenByRefresh(accessToken.RefreshToken);
        }
        else
        {
            accessToken = await this.FetchAccessTokenByClientCredentials();
        }

        return accessToken.Token;
    }

    private AccessToken ParseTokenResponse(RestResponse response, string? currentRefreshToken)
    {
        if (response.StatusCode == 0)
        {
            throw new AccessTokenRequestException("Could not request access token: " + response.ErrorMessage, response.ErrorException!);
        }

        if (!response.IsSuccessful)
        {
            throw new InvalidAccessTokenException("Could not obtain access token, the server returned the status code " + (int) response.StatusCode);
        }

        AccessToken? token;
        try
        {
            token = JsonSerializer.Deserialize<AccessToken>(response.Content ?? "");
        }
        catch (JsonException e)
        {
            throw new InvalidAccessTokenException("Could not parse access token response " + e.Message, e);
        }

        if (token == null || String.IsNullOrEmpty(token.Token))
        {
            throw new InvalidAccessTokenException("The token response contains no access token");
        }

        // the lifetime is stored as timestamp since we need to know later on whether the token is expired
        long expiresIn = token.ExpiresIn > 0 ? token.GetExpiresInTimestamp() : 0;
        string? refreshToken = token.HasRefreshToken() ? token.RefreshToken : currentRefreshToken;

        token = new AccessToken(token.Token, token.TokenType, expiresIn, refreshToken, token.Scope);

        this._tokenStore.Persist(token);

        return token;
    }

    private RestClient NewHttpClient(ICredentials credentials)
    {
        return (new HttpClientFactory(AuthenticatorFactory.Factory(credentials))).Factory();
    }

    private async Task<AccessToken> Request(RestRequest request, string? currentRefreshToken = null)
    {
        HttpBasic credentials = new HttpBasic(this._credentials.ClientId, this._credentials.ClientSecret);

        using RestClient httpClient = this.NewHttpClient(credentials);
        RestResponse response = await httpClient.ExecuteAsync(request);

        return this.ParseTokenResponse(response, currentRefreshToken);
    }
}
