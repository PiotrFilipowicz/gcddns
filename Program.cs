using Google.Apis.Auth.OAuth2;
using Google.Apis.Dns.v1;
using Google.Apis.Dns.v1.Data;
using Google.Apis.Services;
using System.Data.SqlTypes;

public class GoogleCloudDnsUpdater(ServiceAccountCredential serviceAccountCredential) {
    public bool UpdateDnsRecord(string managedZone, string recordName, string recordType, string rrData, int ttl) {

        // Create the DNS service client
        var service = new DnsService(new BaseClientService.Initializer {
            HttpClientInitializer = serviceAccountCredential,
            ApplicationName = "GoogleCloudDnsUpdater"
        });

        // List existing records
        var listRequest = service.ResourceRecordSets.List(serviceAccountCredential.ProjectId, managedZone);
        var records = listRequest.Execute().Rrsets;
        ResourceRecordSet? existingRecord = null;
        foreach (var record in records)
            if (record.Name == recordName && record.Type == recordType) {
                existingRecord = record;
                break;
            }

        if (existingRecord != null && existingRecord.Rrdatas[0] == rrData && existingRecord.Ttl == ttl) {
            WriteMessage($"Change status: No update needed");
            return false;
        }

        // Prepare change: remove old, add new
        var change = new Change {
            Deletions = existingRecord != null ? new[] { existingRecord } : null,
            Additions = new[]
            {
                new ResourceRecordSet
                {
                    Name = recordName,
                    Type = recordType,
                    Ttl = ttl,
                    Rrdatas = new[] { rrData }
                }
            }
        };

        // Apply change
        var changeRequest = service.Changes.Create(change, serviceAccountCredential.ProjectId, managedZone);
        var result = changeRequest.Execute();
        WriteMessage($"Change status: {result.Status}");
        return true;
    }

    public static ServiceAccountCredential? GetServiceAccountCredentialAsync(string jsonPath) {
        //https://docs.cloud.google.com/docs/authentication/client-libraries#external-credentials
        //set GOOGLE_APPLICATION_CREDENTIALS=C:\SVN\Projects\Utils\gcdns\polished-signer--xxxxxx-xxxxxxxxxxxx.json
        //var credential = GoogleCredential.GetApplicationDefault().CreateScoped(DnsService.Scope.CloudPlatform);
        //var credential = GoogleCredential.FromFile(jsonPath).CreateScoped(DnsService.Scope.CloudPlatform);
        ServiceAccountCredential? serviceAccountCredential = ServiceAccountCredential.FromServiceAccountData(new FileStream(jsonPath, FileMode.Open, FileAccess.Read));
        serviceAccountCredential.Scopes = new[] { DnsService.Scope.CloudPlatform };
        //var accessToken = await serviceAccountCredential.GetAccessTokenForRequestAsync();
        return serviceAccountCredential;
    }

    public static async Task<string> GetPublicIpAddressAsync() {
        using var httpClient = new HttpClient();
        return await httpClient.GetStringAsync("https://api.ipify.org"); //https://api.ipify.org or https://ifconfig.me.
    }

    static async Task gcddns(string jsonPath, string zone, string aRecordName, string ipAddress, int ttl) {
        var serviceAccountCredential = GetServiceAccountCredentialAsync(jsonPath);
        if (serviceAccountCredential == null) {
            WriteMessage("Unable to obtain ServiceAccountCredential.");
            return;
        }
        var updater = new GoogleCloudDnsUpdater(serviceAccountCredential);
        updater.UpdateDnsRecord(zone, aRecordName, "A", await GetPublicIpAddressAsync(), ttl);
    }

    public static void WriteMessage(Exception ex) {
        Console.WriteLine($"{DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")} : ({ex.HResult}) - {ex.Message} {ex.StackTrace}");
    }

    public static void WriteMessage(string message) {
        Console.WriteLine($"{DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")} : {message}");
    }

    static DateTime RoundToNearestMinute(DateTime dt) {
        if (dt.Second >= 30)
            dt = dt.AddMinutes(1);
        return new DateTime(dt.Year, dt.Month, dt.Day, dt.Hour, dt.Minute, 0, dt.Kind);
    }

    static int RoundUpToNearestMinute(int seconds) => (seconds + 59) / 60 * 60;

    static async Task Main(string[] args) {
        if (args.Length != 3 && args.Length != 4) {
            WriteMessage("Usage: gcddns <path-to-service-account-json> <managed-zone> <a-record-name> [secondsRepeat]");
            return;
        }
        string jsonPath = args[0];// @"C:\SVN\Projects\Utils\gcdns\polished-signer-xxxxxx-xxxxxxxxxxxx.json";
        string zone = args[1];// "domain-com-pl";
        string aRecordName = args[2];// "ddns.domain.com.pl.";

        if (args.Length == 3) {
            string ipAddress = await GetPublicIpAddressAsync();
            await gcddns(jsonPath, zone, aRecordName, ipAddress, 300);
        }
        else if (args.Length == 4) {
            int ttl = RoundUpToNearestMinute(int.Parse(args[3]));
            string ipAddress = "";
            while (true) {
                DateTime start = RoundToNearestMinute(DateTime.Now);
                try {
                    string newIpAddress = await GetPublicIpAddressAsync();
                    if (newIpAddress != ipAddress) {
                        await gcddns(jsonPath, zone, aRecordName, newIpAddress, ttl);
                        ipAddress = newIpAddress;
                    }
                    else
                        WriteMessage($"IP address is not changed");
                }
                catch (Exception ex) {
                    WriteMessage(ex);
                }
                TimeSpan delaySeconds = TimeSpan.FromSeconds(ttl) - (DateTime.Now - start);
                if(delaySeconds < TimeSpan.Zero)
                    delaySeconds += TimeSpan.FromSeconds(60);
                await Task.Delay(delaySeconds);
            }
        }
        else
            WriteMessage("Usage: gcddns <path-to-service-account-json> <managed-zone> <a-record-name> [secondsRepeat]");
    }
}

