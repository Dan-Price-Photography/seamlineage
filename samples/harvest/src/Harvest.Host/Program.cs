// The sample's whole host. `regenerate` is the one command that rewrites graph.manifest.json, GRAPH.md and graph/*.md
// (run from samples/harvest); it is recorded in the manifest, so the pages' header names it.
return Seamlineage.Hosting.InProc.InProcHost.Main(args, Harvest.HarvestGraph.Define(),
    regenerate: "dotnet run --project src/Harvest.Host -- manifest --graph GRAPH.md --fixtures fixtures");
