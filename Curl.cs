using Microsoft.SqlServer.Server;
using System;
using System.Data.SqlTypes;
using System.Net;
using System.Net.Security;
using System.Reflection;
using System.Threading;
using System.Security.Cryptography.X509Certificates;
using System.IO;
using System.Text;

/// <summary>
/// Provides CURL-like functionalities in T-SQL code.
/// </summary>
public partial class Curl
{
    const string USER_AGENT = "Mozilla/5.0 (Windows; U; Windows NT 10.0; Win64; x64; ru-RU; rv:1.9.2.6) Gecko/20100625 Firefox/3.6.6 (.NET CLR 3.5.30729)";
    static readonly int RETRY_COUNT = 3;
    static readonly int DELAY_ON_ERROR = 50;

    /// <summary>Simultaneous connections to one host (the .NET Framework default is 2).</summary>
    const int CONNECTION_LIMIT = 20;

    /// <summary>
    /// Timeout of POST/PUT/PATCH/DELETE, ms (the .NET default is 100 s). Applied separately to
    /// connecting/sending, to waiting for the response and to each body read/write,
    /// so a single request usually ends within ~3x this value (see README, "Таймауты").
    /// </summary>
    const int SEND_TIMEOUT_MS = 30000;

    /// <summary>
    /// The system proxy of the SQL Server service account, read once per AppDomain
    /// (it used to be read again on every call). It keeps its auto-detected (WPAD) settings,
    /// so a change of proxy settings takes effect after the AppDomain is reloaded.
    /// null if it could not be read: requests then go without this explicit proxy setup.
    /// </summary>
    static readonly IWebProxy SystemProxy;

    /// <summary>
    /// Runs once per AppDomain: registers the certificate callback a single time
    /// (it used to be added again on every HTTPS call), enables TLS 1.0-1.2,
    /// allows CONNECTION_LIMIT connections per host instead of 2, turns off
    /// "Expect: 100-continue" (a wait of up to 350 ms before every POST body)
    /// and reads the system proxy.
    /// </summary>
    static Curl()
    {
        ServicePointManager.ServerCertificateValidationCallback += ValidateRemoteCertificate;
        ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls | SecurityProtocolType.Tls11 | SecurityProtocolType.Tls12;
        ServicePointManager.DefaultConnectionLimit = CONNECTION_LIMIT;
        ServicePointManager.Expect100Continue = false;
        SystemProxy = ReadSystemProxy();
    }

    /// <summary>
    /// An exception in the static constructor would break the whole assembly
    /// (every function fails with TypeInitializationException until the AppDomain is reloaded),
    /// so a failure to read the proxy only turns the explicit proxy setup off.
    /// </summary>
    private static IWebProxy ReadSystemProxy()
    {
        try
        {
            return WebRequest.GetSystemWebProxy();
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>The system proxy for this address, or null if there is none or it is bypassed.</summary>
    private static Uri GetProxyFor(Uri address)
    {
        if (SystemProxy == null || SystemProxy.IsBypassed(address))
            return null;
        return SystemProxy.GetProxy(address);
    }

    /// <summary>
    /// WebClient with a timeout: Timeout covers connecting, sending and waiting for the response,
    /// ReadWriteTimeout covers reading and writing the body (its .NET default is 300 s).
    /// </summary>
    private class TimeoutWebClient : WebClient
    {
        readonly int timeoutMs;

        public TimeoutWebClient(int timeoutMs)
        {
            this.timeoutMs = timeoutMs;
        }

        protected override WebRequest GetWebRequest(Uri address)
        {
            WebRequest request = base.GetWebRequest(address);
            request.Timeout = timeoutMs;
            var http = request as HttpWebRequest;
            if (http != null)
                http.ReadWriteTimeout = timeoutMs;
            return request;
        }
    }

    /// <summary>
    /// CURL.XVERSION(): which build is installed in this database,
    /// e.g. "SqlClrCurl7 1.0.0.7".
    /// </summary>
    [SqlFunction(IsDeterministic = true)]
    [return: SqlFacet(MaxSize = 200)]
    public static SqlString Version()
    {
        AssemblyName name = typeof(Curl).Assembly.GetName();
        return new SqlString(name.Name + " " + name.Version);
    }

    [SqlFunction]
    [return: SqlFacet(MaxSize = -1)]
    public static SqlChars Get(SqlChars H, SqlChars url)
    {
        using (var client = new WebClient())
        {
            client.Encoding = Encoding.UTF8;
            AddHeader(H, client);
            return new SqlChars(client.DownloadString(Uri.EscapeUriString(url.ToSqlString().Value)).ToCharArray());
        }
    }

    [SqlFunction]
    [return: SqlFacet(MaxSize = -1)]
    public static SqlChars GetEncodingFree(SqlChars H, SqlChars url)
    {
        using (var client = new WebClient())
        {
            AddHeader(H, client);
            return new SqlChars(client.DownloadString(Uri.EscapeUriString(url.ToSqlString().Value)).ToCharArray());
        }
    }

    [SqlFunction]
    [return: SqlFacet(MaxSize = -1)]
    public static SqlBytes GetVarbinSSL(SqlChars H, SqlChars url)
    {
        Uri address = new Uri(url.ToSqlString().Value);

        HttpWebRequest request = (HttpWebRequest)WebRequest.Create(address);
        request.Method = "GET";
        AddHeader2(H, request);

        Uri proxyUri = GetProxyFor(address);
        if (proxyUri != null)
        {
            request.Credentials = CredentialCache.DefaultNetworkCredentials;
            request.Proxy = new WebProxy(proxyUri);
            request.Proxy.Credentials = CredentialCache.DefaultNetworkCredentials;
        }
        request.Timeout = 3000;

        using (HttpWebResponse response = (HttpWebResponse)request.GetResponse())
        {
            return new SqlBytes(ReadAll(response));
        }
    }

    [SqlProcedure]
    public static void GetRex(SqlChars H, SqlChars url, out SqlString response, out int httpStatusCode, out SqlString httpStatusDescription)
    {
        httpStatusCode = 200;
        httpStatusDescription = "Success";
        response = "";
        try
        {
            response = Get(H, url).ToSqlString();
        }
        catch (WebException wex)
        {
            byte[] body = HandleWebError(wex, out httpStatusCode, out httpStatusDescription);
            if (body != null)
                response = Encoding.UTF8.GetString(body);
        }
    }

    [SqlProcedure]
    public static void GetVarbinRexSSL(SqlChars H, SqlChars url, out SqlBytes response, out int httpStatusCode, out SqlString httpStatusDescription)
    {
        httpStatusCode = 200;
        httpStatusDescription = "Success";
        response = SqlBytes.Null;
        try
        {
            response = GetVarbinSSL(H, url);
        }
        catch (WebException wex)
        {
            byte[] body = HandleWebError(wex, out httpStatusCode, out httpStatusDescription);
            if (body != null)
                response = new SqlBytes(body);
        }
    }

    [SqlProcedure]
    public static void PostEx(SqlChars H, SqlChars d, SqlChars url, out SqlString response)
    {
        SendEx(H, d, url, "POST", out response);
    }

    [SqlProcedure]
    public static void PostNoCoding(SqlChars H, SqlChars d, SqlChars url, out SqlString response)
    {
        SendNoCoding(H, d, url, "POST", out response);
    }

    [SqlProcedure]
    public static void PostREx(SqlChars H, SqlChars d, SqlChars url, out SqlString response, out int httpStatusCode, out SqlString httpStatusDescription)
    {
        SendWithStatus(H, d, url, "POST", out response, out httpStatusCode, out httpStatusDescription);
    }

    [SqlProcedure]
    public static void PutEx(SqlChars H, SqlChars d, SqlChars url, out SqlString response)
    {
        SendEx(H, d, url, "PUT", out response);
    }

    [SqlProcedure]
    public static void PutREx(SqlChars H, SqlChars d, SqlChars url, out SqlString response, out int httpStatusCode, out SqlString httpStatusDescription)
    {
        SendWithStatus(H, d, url, "PUT", out response, out httpStatusCode, out httpStatusDescription);
    }

    [SqlProcedure]
    public static void PatchEx(SqlChars H, SqlChars d, SqlChars url, out SqlString response)
    {
        SendEx(H, d, url, "PATCH", out response);
    }

    [SqlProcedure]
    public static void PatchREx(SqlChars H, SqlChars d, SqlChars url, out SqlString response, out int httpStatusCode, out SqlString httpStatusDescription)
    {
        SendWithStatus(H, d, url, "PATCH", out response, out httpStatusCode, out httpStatusDescription);
    }

    [SqlProcedure]
    public static void DeleteEx(SqlChars H, SqlChars d, SqlChars url, out SqlString response)
    {
        SendEx(H, d, url, "DELETE", out response);
    }

    [SqlProcedure]
    public static void DeleteREx(SqlChars H, SqlChars d, SqlChars url, out SqlString response, out int httpStatusCode, out SqlString httpStatusDescription)
    {
        SendWithStatus(H, d, url, "DELETE", out response, out httpStatusCode, out httpStatusDescription);
    }

    [SqlProcedure]
    public static void Post(SqlChars H, SqlChars d, SqlChars url)
    {
        SqlString response;
        PostEx(H, d, url, out response);
        SqlContext.Pipe.Send("Request is executed. " + response.ToString());
    }

    [SqlProcedure]
    public static void PostWithRetry(SqlChars H, SqlChars d, SqlChars url)
    {
        SqlString response;
        PostWithRetryEx(H, d, url, out response);
    }

    [SqlProcedure]
    public static void PostWithRetryEx(SqlChars H, SqlChars d, SqlChars url, out SqlString response)
    {
        response = "";
        if (d.IsNull)
            throw new ArgumentException("You must specify data that will be sent to the endpoint", "@d");
        using (var client = new TimeoutWebClient(SEND_TIMEOUT_MS))
        {
            AddHeader(H, client);
            for (int attempt = 1; attempt <= RETRY_COUNT; attempt++)
            {
                try
                {
                    string resp = client.UploadString(
                        Uri.EscapeUriString(url.ToSqlString().Value),
                        d.ToSqlString().Value);
                    SqlContext.Pipe.Send("Request is executed." + resp);
                    response = resp;
                    return;
                }
                catch (Exception ex)
                {
                    SqlContext.Pipe.Send("Error:\t" + ex.Message + ". Waiting " + DELAY_ON_ERROR + "ms.");
                    Thread.Sleep(DELAY_ON_ERROR);
                }
            }
        }
    }

    private static void AddHeader(SqlChars H, WebClient client)
    {
        if (H.IsNull)
            return;
        var header = H.ToSqlString().Value;
        if (string.IsNullOrWhiteSpace(header))
            return;
        foreach (var item in header.Split('|'))
        {
            client.Headers.Add(item);
        }
    }

    private static void AddHeader2(SqlChars H, HttpWebRequest client)
    {
        if (H.IsNull)
            return;
        var header = H.ToSqlString().Value;
        if (string.IsNullOrWhiteSpace(header))
            return;
        foreach (var item in header.Split('|'))
        {
            if (item.Contains("Content-Type"))
            {
                // "Content-Type: application/json" -> "application/json"
                // (as before: the part between the first and second ':')
                string[] parts = item.Split(':');
                client.ContentType = parts.Length >= 2 ? parts[1].Trim() : item;
            }
            else
            {
                client.Headers.Add(item);
            }
        }
    }

    private static void SendEx(SqlChars H, SqlChars d, SqlChars url, string method, out SqlString response)
    {
        response = Send(H, d, url, method, Encoding.UTF8);
    }

    private static void SendNoCoding(SqlChars H, SqlChars d, SqlChars url, string method, out SqlString response)
    {
        // Encoding.Default is what WebClient uses when no encoding is set (the server's ANSI code page).
        response = Send(H, d, url, method, Encoding.Default);
    }

    private static string Send(SqlChars H, SqlChars d, SqlChars url, string method, Encoding encoding)
    {
        Uri address = new Uri(url.ToSqlString().Value);
        if (address.Scheme == Uri.UriSchemeHttps)
            SqlContext.Pipe.Send("Secure Http request.");

        using (var client = new TimeoutWebClient(SEND_TIMEOUT_MS))
        {
            AddHeader(H, client);
            client.Headers["User-Agent"] = USER_AGENT;

            if (d.IsNull)
                throw new ArgumentException("You must specify data that will be sent to the endpoint", "@d");

            Uri proxyUri = GetProxyFor(address);
            if (proxyUri != null)
            {
                client.Credentials = CredentialCache.DefaultCredentials;
                client.Proxy = new WebProxy(proxyUri);
                client.Proxy.Credentials = CredentialCache.DefaultCredentials;
            }

            client.Encoding = encoding;
            return client.UploadString(
                Uri.EscapeUriString(url.ToSqlString().Value),
                method.ToUpper(),
                d.ToSqlString().Value);
        }
    }

    private static void SendWithStatus(SqlChars H, SqlChars d, SqlChars url, string method, out SqlString response, out int httpStatusCode, out SqlString httpStatusDescription)
    {
        httpStatusCode = 200;
        httpStatusDescription = "Success";
        response = "";
        try
        {
            SendEx(H, d, url, method, out response);
        }
        catch (WebException wex)
        {
            byte[] body = HandleWebError(wex, out httpStatusCode, out httpStatusDescription);
            if (body != null)
                response = Encoding.UTF8.GetString(body);
        }
        catch (Exception ex)
        {
            httpStatusCode = 0;
            httpStatusDescription = ex.Message;
            response = ex.Message;
        }
    }

    /// <summary>
    /// Turns a WebException into status code, description and response body.
    /// HTTP errors (4xx/5xx): the server's status code and body.
    /// Network errors (timeout, DNS, connection refused): code 0, "Status: message", no body.
    /// </summary>
    private static byte[] HandleWebError(WebException wex, out int httpStatusCode, out SqlString httpStatusDescription)
    {
        var http = wex.Response as HttpWebResponse;
        if (http == null)
        {
            httpStatusCode = 0;
            httpStatusDescription = wex.Status + ": " + wex.Message;
            return null;
        }
        using (http)
        {
            httpStatusCode = (int)http.StatusCode;
            httpStatusDescription = http.StatusDescription;
            return ReadAll(http);
        }
    }

    private static byte[] ReadAll(WebResponse response)
    {
        using (Stream input = response.GetResponseStream())
        using (var buffer = new MemoryStream())
        {
            input.CopyTo(buffer);
            return buffer.ToArray();
        }
    }

    private static bool ValidateRemoteCertificate(object sender, X509Certificate cert, X509Chain chain, SslPolicyErrors error)
    {
        // Every certificate is accepted (self-signed included). Not changed on purpose.
        return true;
        //if (error == System.Net.Security.SslPolicyErrors.None)
        //{
        //    return true;
        //}
        //return false;
    }
};
