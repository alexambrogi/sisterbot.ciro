using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace SisterBot.Ciro;

internal class Common
{
    internal static IConfiguration Configuration { get; set; } = null!;
    internal static int DefaultCommandTimeout { get; set; }
    internal static ConnectionData ConnectionDataToCiro { get; set; } = null!;
    internal static ConnectionData ConnectionDataToSister { get; set; } = null!;
    internal static int TimeZoneAdd { get; set; }
    internal static string TenantId { get; set; } = string.Empty;
    internal static string ClientId { get; set; } = string.Empty;
    internal static string ClientSecret { get; set; } = string.Empty;
    internal static string FromEmail { get; set; } = string.Empty;
    internal static DatabaseMySQL.SqlConnectionInfo ConnectionDataToAZSupport { get; set; } = null!;

}
