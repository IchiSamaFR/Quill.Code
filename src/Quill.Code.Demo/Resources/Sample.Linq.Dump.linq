// Dump formats, on the SQLite demo database: F5 runs, one tab per Dump, the JSON goes to Messages.
// The navigations (o.Customer, o.OrderLines) come from the foreign keys of the database.

var orders = Db.Orders
    .Where(o => o.Status == "Delivered")
    .OrderBy(o => o.Id)
    .Select(o => new
    {
        o.Id,
        Customer = new { o.Customer.Name, o.Customer.City },
        Lines = o.OrderLines.Select(l => new { Product = l.Product.Name, l.Quantity, l.UnitPrice }).ToList(),
    })
    .ToList();

// One column per member and per item: Customer.Name, Lines[0].Product...
orders.Dump("Dump");

// Sub-tables to unfold in their cell.
orders.DumpTree("DumpTree");

// One row per line, the order repeated, as a SQL join.
orders.DumpJoin("DumpJoin");

// Text, also returned to the script.
string json = orders.Take(1).DumpJson("DumpJson");
Log.Information($"{json.Length} characters of JSON.");

// A loaded navigation is shown, not the one going back to the order (Customer.Orders).
Db.Orders.Include(o => o.Customer).OrderBy(o => o.Id).Take(5).Dump("Loaded navigation");

// maxDepth: levels to unfold.
orders.DumpTree("One level", maxDepth: 1);
