using Google.Apis.Auth.OAuth2;
using Google.Apis.Dns.v1;
using Google.Apis.Dns.v1.Data;
using Google.Apis.Services;
using System;
using System.Net;
using System.Runtime.CompilerServices;

public class GoogleCloudDnsUpdater(ServiceAccountCredential serviceAccountCredential) {
    public bool UpdateDnsRecord(string managedZone, string recordName, string recordType, string rrData) {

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

        if (existingRecord != null && existingRecord.Rrdatas[0] == rrData) {
            Console.WriteLine($"Change status: No update needed");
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
                    Ttl = existingRecord != null ? existingRecord.Ttl : 300,
                    Rrdatas = new[] { rrData }
                }
            }
        };

        // Apply change
        var changeRequest = service.Changes.Create(change, serviceAccountCredential.ProjectId, managedZone);
        var result = changeRequest.Execute();
        Console.WriteLine($"Change status: {result.Status}");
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

    static async Task gcddns(string jsonPath, string zone, string aRecordName) {
        var serviceAccountCredential = GetServiceAccountCredentialAsync(jsonPath);
        if (serviceAccountCredential == null) {
            Console.WriteLine("Unable to obtain ServiceAccountCredential.");
            return;
        }
        var updater = new GoogleCloudDnsUpdater(serviceAccountCredential);
        updater.UpdateDnsRecord(zone, aRecordName, "A", await GetPublicIpAddressAsync());
    }

    static async Task Main(string[] args) {
        if (args.Length < 3) {
            Console.WriteLine("Usage: gcddns <path-to-service-account-json> <managed-zone> <a-record-name> [secondsRepeat]");
            return;
        }
        string jsonPath = args[0];// @"C:\SVN\Projects\Utils\gcdns\polished-signer-xxxxxx-xxxxxxxxxxxx.json";
        string zone = args[1];// "domain-com-pl";
        string aRecordName = args[2];// "ddns.domain.com.pl.";
        await gcddns(jsonPath, zone, aRecordName);

        if (args.Length >= 4 && int.TryParse(args[3], out int secondsRepeat))
            while (true) {
                await Task.Delay(TimeSpan.FromSeconds(secondsRepeat));
                await gcddns(jsonPath, zone, aRecordName);
            }
    }
}

