using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using FreshRoot;
using MySqlConnector;

Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
Console.OutputEncoding=new UTF8Encoding(false);
if(string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CN100_MYSQL_CONNECTION")))
    throw new InvalidOperationException("Explicit disposable CN100_MYSQL_CONNECTION is required.");
var cfg=new AppConfig();
string connection=MySqlNativeStorage.Connection(cfg);
var db=new MySqlConnectionStringBuilder(connection);
if(db.Server!="127.0.0.1" || db.Port!=33360 ||
    !Regex.IsMatch(db.Database,@"^dnf100_audit_\d{8}_\d{6}$") ||
    string.IsNullOrWhiteSpace(db.UserID) || db.UserID.Equals("root",StringComparison.OrdinalIgnoreCase) ||
    string.IsNullOrEmpty(db.Password))
    throw new InvalidOperationException("Only a dedicated local audit schema and non-root account are allowed.");
using(var preflight=new MySqlConnection(connection))
{
    preflight.Open();
    using var version=new MySqlCommand("SELECT VERSION()",preflight);
    string server=Convert.ToString(version.ExecuteScalar())??"";
    if(!Regex.IsMatch(server,@"^8\.4\.13(?:$|[-+ ])"))
        throw new InvalidOperationException("This integration requires MySQL 8.4.13.");
    using var empty=new MySqlCommand("SELECT COUNT(*) FROM information_schema.tables WHERE table_schema=DATABASE()",preflight);
    if(Convert.ToInt64(empty.ExecuteScalar())!=0)
        throw new InvalidOperationException("The audit schema must be newly created and empty; no reset or reuse is permitted.");
}
string root=Path.GetFullPath(Path.Combine("artifacts","native-raid-mysql",db.Database));
Directory.CreateDirectory(root);
var log=new FileLog(root);
CharStore.InitializeMySql(cfg);
var store=new CharStore(cfg,log,root);
if(store.Backend!="mysql" || store.Counts()!=(0,0) ||
   GmPanelRates.FreeTickets || GmPanelRates.UnlimitedEntries || GmPanelRates.FreeFatigue)
    throw new InvalidOperationException("Expected fresh MySQL storage and unmodified entry rules.");

int checks=0;
void Check(bool ok,string label)
{
    if(!ok) throw new InvalidOperationException("FAIL "+label);
    checks++;
    Console.WriteLine("PASS "+label);
}
var suite=new RaidMySqlSuite(cfg,store,log,root,Check);
suite.Run();
Check(store.ValidateDb().Ok && !File.Exists(Path.Combine(root,"state","store.json")),
    "isolated MySQL world validates, no local persistence fallback");
Console.WriteLine($"Native raid MySQL integration: {checks} assertions passed (actual production C656/C658/C15/C16/C37/C660; no original client, listening socket, external DB or deployment).");
