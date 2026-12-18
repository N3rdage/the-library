using BookTracker.Tools.SetImport;

return await SetImportRunner.RunAsync(
    args,
    Console.Out,
    Console.Error,
    Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection"));
