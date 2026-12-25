// The programs behind the module "NoSQL and search". See README.md in the folder above for the servers they need.
using NoSqlLab;

await (args switch
{
    ["stores"] => Stores.RunAsync(),                 // PostgreSQL (tables and documents) and Redis: the same shop, five questions
    ["twice"] => Stores.TwiceAsync(),                // two stores, one truth: what's missing after a crash in between
    ["array"] => Documents.ArrayAsync(),             // reviews inside of the product, until it doesn't fit any more      (Cosmos DB emulator)
    ["page"] => Documents.PageAsync(),               // five documents that point at each other, or one with everything in it (emulator)
    ["etag"] => Documents.EtagAsync(),               // fifty people change the same document                              (emulator)
    ["batch"] => Documents.BatchAsync(),             // several documents at once, in one partition and in two              (emulator)
    ["old"] => Documents.OldAsync(),                 // documents from two years ago and code from today                    (emulator)
    ["feed"] => Documents.FeedAsync(),               // what the change feed shows, what it doesn't, and what it shows twice (emulator)
    ["gone"] => Documents.GoneAsync(),               // deleted for real, or marked with a time to live                   (emulator)
    ["partitions"] => Task.Run(Partitions.Run),      // a model: hot partitions, 429, and questions to all partitions
    ["bill"] => Task.Run(Partitions.Bill),           // a model: the scenario with the bill that has tripled
    ["ranges"] => Documents.RangesAsync(),           // how many partitions does a container have?                         (emulator)
    ["stale"] => Task.Run(Partitions.Stale),         // a model: reading one's own write in another region
    ["index"] => Search.IndexAsync(),                // a million products: LIKE, full-text search in PostgreSQL, Lucene
    ["words"] => Task.Run(Search.Words),             // what an analyzer makes of a text, and what happens if two don't match
    ["slips"] => Task.Run(Search.Slips),             // one slip allowed: lapm finds lamps, and lamp finds clamps
    ["score"] => Task.Run(Search.Score),             // why this one comes first: BM25 taken apart
    ["pages"] => Task.Run(Search.Pages),             // page 1 and page 50,000
    ["facets"] => Task.Run(Search.Facets),           // counts next to the results
    ["fresh"] => Task.Run(Search.Fresh),             // saved, but not to be found yet; and the price of making each one visible
    ["swap"] => Search.SwapAsync(),                  // a new index while the old one goes on answering
    ["judge"] => Task.Run(Search.Judge),             // is the new ranking better? Five questions with known answers
    _ => Task.Run(() => Console.WriteLine("stores | twice | array | page | etag | batch | old | feed | gone | partitions | bill | ranges | stale | index | words | slips | score | pages | facets | fresh | swap | judge")),
});
