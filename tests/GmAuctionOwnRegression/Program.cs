using FreshRoot;
using System.Text.Json;
using System.Text;

const long now = 1000;
var list = new[]
{
    new GmAuctionOwnRead.Offer(ulong.MaxValue, 7, "owner", 3037, 9, 2, 18, 900, 1100, false, false),
    new GmAuctionOwnRead.Offer(3, 7, "owner", 3033, 10, 3, 30, 900, 1200, false, false),
    new GmAuctionOwnRead.Offer(2, 7, "owner", 3037, 5, 2, 10, 850, 1200, false, false),
    new GmAuctionOwnRead.Offer(4, 8, "owner", 3037, 1, 1, 1, 900, 1200, false, false),
    new GmAuctionOwnRead.Offer(5, 7, "other", 3037, 2, 1, 2, 900, 1200, false, false),
    new GmAuctionOwnRead.Offer(6, 7, "Owner", 3037, 3, 1, 3, 900, 1200, false, false),
    new GmAuctionOwnRead.Offer(7, 7, "owner", 3037, 4, 1, 4, 900, now, false, false),
    new GmAuctionOwnRead.Offer(8, 7, "owner", 0, 0, 0, 0, 900, 1200, false, true),
    new GmAuctionOwnRead.Offer(9, 7, "owner", 3037, 6, 1, 6, 900, 1200, true, false),
    new GmAuctionOwnRead.Offer(10, 0, "system", 3037, 12, 1, 12, 900, 1200, true, false),
};
int assertions = 0;
void Check(bool ok, string msg)
{
    if (!ok) throw new Exception("FAIL: " + msg);
    assertions++;
    Console.WriteLine("PASS: " + msg);
}
void Reject(Action action, string msg)
{
    try { action(); }
    catch (InvalidDataException) { Check(true, msg); return; }
    Check(false, msg);
}
GmAuctionOwnRead.Query Parse(string json) { using var doc = JsonDocument.Parse(json); return GmAuctionOwnRead.Parse(doc.RootElement); }
var q = Parse("""{"characterId":7,"accountId":"owner","page":1,"pageSize":2}""");
string? Owner(int id) => id == 7 ? "owner" : null;
GmAuctionOwnRead.Snapshot Snapshot() => new(list);
GmAuctionOwnRead.PageResult Read(GmAuctionOwnRead.Query query, bool enabled = true) =>
    GmAuctionOwnRead.Read(query, Owner, Snapshot, enabled, now);
string before = JsonSerializer.Serialize(list);
var first = Read(q);
Check(first.MarketEnabled && first.Total == 3 && first.Rows.Length == 2, "exclude other role/account, bot, expiry and consignment");
Check(first.Rows.Select(l => l.ListingId).SequenceEqual(new[]{ulong.MaxValue.ToString(), "3"}), "stable time/id sort, ulong id preserved");
Check(Read(q with {Page=2}).Rows.Single().ListingId == "2", "second page and total");
var filtered = Read(Parse("""{"characterId":7,"accountId":"owner","itemId":3037,"page":1,"pageSize":1}"""));
Check(filtered.Total == 2 && filtered.Rows.Single().ItemId == 3037, "item filter precedes paging");
Check(Read(q with {Page=int.MaxValue, PageSize=100}).Rows.Length == 0, "large offset cannot overflow");
Check(Read(q with {ItemId=999}).Total == 0, "valid missing item returns empty");
Check(!Read(q,false).MarketEnabled && Read(q,false).Total == 0, "disabled service reports unavailable, not in sale");
Check(JsonSerializer.Serialize(list) == before, "read does not mutate inventory listings");
list[0] = list[0] with {Count=123};
Check(first.Rows[0].Count == "9", "snapshot DTO is not aliased to source");
var expected = new[]{"ListingId","ItemId","Count","UnitPrice","TotalPrice","ListedAt","ExpiresAt"};
using(var serialized=JsonDocument.Parse(JsonSerializer.Serialize(first.Rows[0])))
    Check(serialized.RootElement.EnumerateObject().Select(p=>p.Name).Order().SequenceEqual(expected.Order()), "only allowed scalar fields");
int reads=0;
Reject(()=>GmAuctionOwnRead.Read(q with {AccountId="other"}, Owner, ()=>{reads++;return Snapshot();}, true,now), "wrong account rejected");
Reject(()=>GmAuctionOwnRead.Read(q with {CharacterId=8}, Owner, ()=>{reads++;return Snapshot();}, true,now), "missing role rejected");
Check(reads == 0, "unauthorized requests never load snapshot");
int ownerChecks=0;
Reject(()=>GmAuctionOwnRead.Read(q, _=>++ownerChecks==1?"owner":"other", Snapshot,true,now), "ownership changes after read rejected");
foreach(var invalid in new[]{
    """{"characterId":0,"accountId":"owner"}""",
    """{"characterId":7}""",
    """{"characterId":7,"accountId":""}""",
    """{"characterId":7,"accountId":"owner","page":0}""",
    """{"characterId":7,"accountId":"owner","pageSize":101}""",
    """{"characterId":7,"accountId":"owner","pageSize":-1}""",
    """{"characterId":7,"accountId":"owner","itemId":0}""",
    """{"characterId":7,"accountId":"owner","itemId":-1}""",
    """{"characterId":7,"accountId":"owner","itemId":4294967296}""",
    """{"characterId":7,"accountId":"owner","itemId":"3037"}""",
    """{"characterId":7,"accountId":"owner","accountId":"other"}""",
    """{"characterId":7,"accountId":"owner","write":true}""",
}) Reject(()=>Parse(invalid),"invalid request: "+invalid);
Check(Parse("""{"characterId":7,"accountId":"owner","itemId":null}""").PageSize == 20, "explicit null filter and defaults");
byte[] Utf(string text)=>Encoding.UTF8.GetBytes(text);
Reject(()=>GmAuctionOwnRead.ReadDocument(null,()=>false),"missing durable snapshot is unavailable, not empty");
Check(GmAuctionOwnRead.ReadDocument(Utf("""{"NextId":1,"Listings":[],"Bids":[],"History":[],"Mails":[]}"""),()=>false).Offers.Length==0,"explicit durable empty listing snapshot is valid");
Reject(()=>GmAuctionOwnRead.ReadDocument(null,()=>true),"legacy file requires explicit import");
Reject(()=>GmAuctionOwnRead.ReadDocument(Utf("""{"NextId":1,"Pending":{},"Listings":[],"Bids":[],"History":[],"Mails":[]}"""),()=>false),"pending transaction cannot recover from query");
Reject(()=>GmAuctionOwnRead.ReadDocument(Utf("{}"),()=>false),"incomplete snapshot rejected");
Reject(()=>GmAuctionOwnRead.ReadDocument(Utf("""{"NextId":1,"Pending":{},"Pending":null,"Listings":[],"Bids":[],"History":[],"Mails":[]}"""),()=>false),"duplicate property cannot conceal pending transaction");
Reject(()=>GmAuctionOwnRead.ReadDocument(Utf("not json"),()=>false),"corrupt document rejected");
Reject(()=>GmAuctionOwnRead.ReadDocument(Utf("""{"NextId":1,"Listings":[],"Bids":[],"History":[],"Mails":null}"""),()=>false),"invalid storage array rejected");
Reject(()=>GmAuctionOwnRead.ReadDocument(Utf("""{"NextId":1,"Listings":[{}],"Bids":[],"History":[],"Mails":[]}"""),()=>false),"invalid listing rejected");
var persisted = JsonSerializer.SerializeToUtf8Bytes(new{NextId=11, Listings=list, Bids=Array.Empty<int>(),History=Array.Empty<int>(),Mails=Array.Empty<int>()});
var persistedBefore = Convert.ToHexString(persisted);
var fromDisk = GmAuctionOwnRead.Read(q,Owner,()=>GmAuctionOwnRead.ReadDocument(persisted,()=>false),true,now);
Check(fromDisk.Total == 3 && fromDisk.Rows.Length == 2,"production document reader uses same projection");
Check(Convert.ToHexString(persisted) == persistedBefore,"durable input bytes unchanged");
var durable = GmAuctionOwnRead.ReadDocument(persisted,()=>false);
Check(GmAuctionOwnRead.VerifySnapshot(durable,new(list.ToArray(),11)) == durable,"matching live and durable scalar snapshots");
Reject(()=>GmAuctionOwnRead.VerifySnapshot(durable,new(list.ToArray(),12)),"stale revision marker rejected");
var changed = list.ToArray(); changed[0]=changed[0] with {Count=999};
Reject(()=>GmAuctionOwnRead.VerifySnapshot(durable,new(changed,11)),"live differs from durable, reject rather than recover");
Reject(()=>GmAuctionOwnRead.Read(q,Owner,()=>new(new[]{list[0],list[0]}),true,now),"duplicate listing IDs rejected");
Reject(()=>GmAuctionOwnRead.Read(q,Owner,()=>new(new[]{list[0] with {Count=0}}),true,now),"invalid own count rejected");
Console.WriteLine($"PASS {assertions} assertions (production read contract; no database, network, game or GUI)");
