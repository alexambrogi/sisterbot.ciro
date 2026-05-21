using DatabaseMsSQL;
using DatabaseMySQL;
using IDatabase;
using Microsoft.Extensions.Logging.Configuration;
using Microsoft.Extensions.Logging.EventLog;
using SisterBot.Ciro;
using SisterBot.CRUD.Repository.Interfaces;
using SisterBot.CRUD.Repository.Sql;



var configuration = new ConfigurationBuilder()
    .AddJsonFile("appsettings.json")
    .Build();

Common.Configuration = configuration;

if (configuration.GetConnectionString("SisterDatabase") != null) Common.ConnectionDataToSister = new ConnectionData(configuration.GetConnectionString("SisterDatabase")!);
Common.DefaultCommandTimeout = configuration.GetConnectionString("DefaultCommandTimeout") == null ? 10000 : Convert.ToInt32(configuration.GetConnectionString("DefaultCommandTimeout"));
Common.TimeZoneAdd = configuration.GetConnectionString("TimeZoneAdd") == null ? 0 : Convert.ToInt32(configuration.GetConnectionString("TimeZoneAdd"));
Common.TenantId = (configuration.GetConnectionString("TenantId") == null ? "" : configuration.GetConnectionString("TenantId")) ?? string.Empty;
Common.ClientId = (configuration.GetConnectionString("ClientId") == null ? "" : configuration.GetConnectionString("ClientId")) ?? string.Empty;
Common.ClientSecret = (configuration.GetConnectionString("ClientSecret") == null ? "" : configuration.GetConnectionString("ClientSecret")) ?? string.Empty;
Common.FromEmail = (configuration.GetConnectionString("FromEmail") == null ? "" : configuration.GetConnectionString("FromEmail")) ?? string.Empty;
// Generale.LogWriter = new Log.Windows.Writer("SisterBot.Ciro", "SisterBot.CiroLog");

if (configuration.GetConnectionString("AZSupportDB") != null)
{
    Common.ConnectionDataToAZSupport = new DatabaseMySQL.SqlConnectionInfo();
    Common.ConnectionDataToAZSupport.ConnectionString = configuration.GetConnectionString("AZSupportDB")!;
}

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddWindowsService(options =>
{
    options.ServiceName = "SisterBot.Ciro";
});

LoggerProviderOptions.RegisterProviderOptions<EventLogSettings, EventLogLoggerProvider>(builder.Services);

builder.Services.AddSingleton<ISISTERBOTRepository, SqlSISTERBOTRepository>(_ => new SqlSISTERBOTRepository(Common.ConnectionDataToSister.ConnectionString, Common.DefaultCommandTimeout));


if (Common.ConnectionDataToAZSupport?.ConnectionString != null)
    builder.Services.AddSingleton<IInstance, DatabaseMySQL.Instance>(_ =>
        new DatabaseMySQL.Instance(Common.ConnectionDataToAZSupport.ConnectionString, Common.DefaultCommandTimeout));




builder.Services.AddHostedService<Worker>();

var host = builder.Build();
host.Run();
