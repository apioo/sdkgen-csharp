/*
 * SDKgen is a powerful code generator to automatically build client SDKs for your REST API.
 * For the current version and information visit <https://sdkgen.app>
 *
 * Copyright (c) Christoph Kappestein <christoph.kappestein@gmail.com>
 *
 * For the full copyright and license information, please view the LICENSE
 * file that was distributed with this source code.
 */

using RestSharp;
using RestSharp.Authenticators;

namespace Sdkgen.Client.Authenticator;

public class ApiKeyAuthenticator : AuthenticatorBase, IAuthenticator
{
    private readonly Credentials.ApiKey _credentials;

    public ApiKeyAuthenticator(Credentials.ApiKey credentials) : base("")
    {
        this._credentials = credentials;
    }

    protected override async ValueTask<Parameter> GetAuthenticationParameter(string accessToken)
    {
        if (this._credentials.In == "query")
        {
            return new QueryParameter(this._credentials.Name, this._credentials.Token);
        }

        return new HeaderParameter(this._credentials.Name, this._credentials.Token);
    }
}