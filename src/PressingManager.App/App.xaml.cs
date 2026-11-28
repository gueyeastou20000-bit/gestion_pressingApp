using System;
using System.IO;
using System.Windows;
using Microsoft.EntityFrameworkCore;
using PressingManager.Infrastructure.Data;

namespace PressingManager.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        string dossier = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "PressingManager"
        );

        Directory.CreateDirectory(dossier);

        string cheminBase = Path.Combine(dossier, "pressingmanager.db");

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite($"Data Source={cheminBase}")
            .Options;

        using var db = new AppDbContext(options);

        db.Database.Migrate();
    }
}