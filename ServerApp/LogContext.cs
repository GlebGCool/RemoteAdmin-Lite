using Microsoft.EntityFrameworkCore;
using ServerApp;
using System.IO;

/// <summary>
/// Контекст базы данных Entity Framework Core.
/// Использует SQLite для сохранения логов в файл.
/// </summary>
public class LogContext : DbContext
{
    public DbSet<EventLog> EventLogs { get; set; }

    // Путь к файлу базы данных SQLite
    private readonly string DbPath = "ServerLog.db";

    public LogContext()
    {
        // Создание базы данных, если она еще не существует
        if (!File.Exists(DbPath))
        {
            Database.EnsureCreated();
        }
    }

    protected override void OnConfiguring(DbContextOptionsBuilder options)
    {
        // Настройка использования SQLite
        options.UseSqlite($"Data Source={DbPath}");
    }
}