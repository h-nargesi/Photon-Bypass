namespace PhotonBypass.Domain.Plan;

/// <summary>
/// The website group's calculator. Days follow the old traffic formula.
/// Price is the catalog formula that used to live on the default price row.
/// </summary>
public static class WebsitePlanCalculator
{
    public const string Source = """
        using System;
        using System.Text.Json;

        public class Calculator
        {
            public static string Compute(string json)
            {
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                long traffic = ReadLong(root, "trafficBytes");
                int users = ReadInt(root, "users", 1);
                long packages = traffic / 1073741824 / 25;
                int bonus = 60 + (int)packages * 30;
                int fine = 5 * Fine(users);
                int days = bonus - fine;
                int price = 60 + users * 10 + (int)packages * 50;
                return "{\"price\":" + price
                    + ",\"days\":" + days
                    + ",\"trafficBytes\":" + traffic
                    + ",\"connections\":" + users
                    + ",\"bandwidth\":null}";
            }

            static int Fine(int users)
            {
                if (users <= 1) return 0;
                if (users >= 5) return users + 3;
                return (int)(4.5 * users - 3 - users * users / 2.0);
            }

            static long ReadLong(JsonElement root, string name)
            {
                if (!root.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null) return 0;
                return value.GetInt64();
            }

            static int ReadInt(JsonElement root, string name, int fallback)
            {
                if (!root.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null) return fallback;
                return value.GetInt32();
            }
        }
        """;
}
