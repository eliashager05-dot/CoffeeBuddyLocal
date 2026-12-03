using CoffeeBuddy.Server;

// Freischalt-Codes erzeugen statt den Server zu starten: unlock-codes <option> <anzahl>
if (args is ["unlock-codes", var unlockItem, var countText, ..])
{
    var config = WebApplication.CreateBuilder(args[3..]).Configuration;
    var secret = config.GetSection(CoffeeBuddyOptions.Section).Get<CoffeeBuddyOptions>()?.UnlockSecret ?? "";
    if (!int.TryParse(countText, out var count) || count < 1)
    {
        Console.Error.WriteLine("Aufruf: unlock-codes <option> <anzahl>, z. B. unlock-codes maid 10");
        return 1;
    }
    try
    {
        foreach (var code in UnlockCodes.Generate(secret, unlockItem, count)) Console.WriteLine(code);
        return 0;
    }
    catch (ArgumentException ex)
    {
        Console.Error.WriteLine(ex.Message);
        return 1;
    }
}

// Dienste, Endpunkte und Hub stehen in ServerApp (auch der Client nutzt sie, wenn er im lokalen Netzwerk Gastgeber ist).
var app = ServerApp.Build(new WebApplicationOptions { Args = args });

app.Run();
return 0;

public partial class Program;
