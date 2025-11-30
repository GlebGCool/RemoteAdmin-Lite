using System;

/// <summary>
/// Модель данных для сохранения в базе данных через Entity Framework.
/// Хранит историю команд и ответов.
/// </summary>
public class EventLog
{
    // Id будет автоматически назначен как первичный ключ
    public int Id { get; set; }

    // Поля, которые будут столбцами в таблице "EventLogs"
    public DateTime Timestamp { get; set; }
    public string ClientId { get; set; }
    public string EventType { get; set; } // Например: "COMMAND_SENT", "STATUS_RECEIVED"
    public string Message { get; set; }
}