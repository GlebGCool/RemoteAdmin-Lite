using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using static System.Console;

namespace ServerApp
{
    public class Server
    {
        private const int Port = 45000;
        private static readonly IPAddress LocalIp = IPAddress.Any;

        private TcpListener _listener;
        private TcpClient _currentClient; // В этой простой версии храним ссылку на одного клиента
        private bool _isRunning = true;

        // ФУНКЦИИ-ПОМОЩНИКИ ДЛЯ СЕТИ И JSON

        /// <summary>
        /// Отправляет пакет в формате JSON через сетевой поток.
        /// </summary>
        private static void SendJson(TcpClient client, NetworkPacket packet)
        {
            try
            {
                string jsonString = JsonSerializer.Serialize(packet);
                byte[] data = Encoding.UTF8.GetBytes(jsonString + "\n"); // Добавляем разделитель

                NetworkStream stream = client.GetStream();
                stream.Write(data, 0, data.Length);
                WriteLine($"[SERVER->CLIENT] Отправлена команда: {packet.Command}");
            }
            catch (Exception ex)
            {
                WriteLine($"Ошибка при отправке JSON: {ex.Message}");
            }
        }

        /// <summary>
        /// Принимает пакет в формате JSON из сетевого потока.
        /// </summary>
        private static NetworkPacket ReceiveJson(TcpClient client)
        {
            NetworkStream stream = client.GetStream();
            // Используем StreamReader для чтения строки (чтобы не обрабатывать байты вручную)
            using (var reader = new System.IO.StreamReader(stream, Encoding.UTF8, false, 4096, true))
            {
                // Читаем до символа новой строки (который мы добавили при отправке)
                string jsonString = reader.ReadLine();
                if (string.IsNullOrEmpty(jsonString)) return null;

                // Десериализация
                return JsonSerializer.Deserialize<NetworkPacket>(jsonString);
            }
        }

        // ФУНКЦИИ-ПОМОЩНИКИ ДЛЯ EF CORE

        /// <summary>
        /// Сохраняет событие в базу данных.
        /// </summary>
        private static void LogEvent(string clientId, string type, string message)
        {
            try
            {
                using (var context = new LogContext())
                {
                    var logEntry = new EventLog
                    {
                        Timestamp = DateTime.UtcNow,
                        ClientId = clientId,
                        EventType = type,
                        Message = message
                    };
                    context.EventLogs.Add(logEntry);
                    context.SaveChanges();
                    WriteLine($"[DB] Лог сохранен: {type} от {clientId}");
                }
            }
            catch (Exception ex)
            {
                WriteLine($"Ошибка при записи в БД: {ex.Message}");
            }
        }


        // ОСНОВНАЯ ЛОГИКА СЕРВЕРА

        /// <summary>
        /// Поток-слушатель: ждет новых клиентов
        /// </summary>
        public void StartListener()
        {
            try
            {
                _listener = new TcpListener(LocalIp, Port);
                _listener.Start();
                WriteLine($"Сервер запущен. Ожидание подключения на {LocalIp}:{Port}...");

                while (_isRunning)
                {
                    // Асинхронно ждем клиента
                    if (_listener.Pending())
                    {
                        TcpClient client = _listener.AcceptTcpClient();
                        WriteLine("[INFO] Клиент подключен.");

                        // Если уже есть подключенный клиент, закрываем старый
                        if (_currentClient != null && _currentClient.Connected)
                        {
                            _currentClient.Close();
                        }
                        _currentClient = client;

                        // Запускаем обработку нового клиента в отдельном потоке
                        Thread clientThread = new Thread(() => HandleClient(client));
                        clientThread.IsBackground = true; // Поток завершится при закрытии программы
                        clientThread.Start();

                        // Логируем успешное подключение
                        LogEvent("SERVER", "CONNECTION", $"Новый клиент подключен с {client.Client.RemoteEndPoint}");
                    }
                    Thread.Sleep(100); // Небольшая задержка, чтобы не нагружать процессор
                }
            }
            catch (SocketException e)
            {
                WriteLine($"SocketException: {e.Message}");
            }
            finally
            {
                _listener?.Stop();
            }
        }

        /// <summary>
        /// Поток обработки клиента: принимает сообщения и отвечает.
        /// </summary>
        private void HandleClient(TcpClient client)
        {
            try
            {
                while (client.Connected)
                {
                    // Пытаемся получить пакет от клиента
                    NetworkPacket receivedPacket = ReceiveJson(client);

                    if (receivedPacket == null) continue;

                    WriteLine($"[CLIENT->SERVER] Получен пакет: {receivedPacket}");
                    LogEvent(receivedPacket.ClientId, receivedPacket.Command, receivedPacket.Data); // Логирование

                    if (receivedPacket.Command == "STATUS_UPDATE")
                    {
                        WriteLine($"\t-- Статус ПК ({receivedPacket.ClientId}): {receivedPacket.Data}");
                    }
                }
            }
            catch (Exception ex)
            {
                // Если клиент отключился или произошла ошибка чтения
                WriteLine($"[WARNING] Клиент отключился или ошибка: {ex.Message}");
                LogEvent("SERVER", "DISCONNECT", $"Клиент отключился.");
                _currentClient = null; // Сбрасываем ссылку
            }
        }


        // ГЛАВНЫЙ ПОТОК

        public void Start()
        {
            // Запуск слушателя в фоновом потоке
            Thread listenerThread = new Thread(StartListener);
            listenerThread.IsBackground = true;
            listenerThread.Start();

            // Основной цикл для ввода команд админа
            WriteLine("\nВведите команду для отправки клиенту (например, 'LOCK'):");
            WriteLine("-------------------------------------------------------");

            while (_isRunning)
            {
                string input = ReadLine()?.ToUpperInvariant();

                if (string.IsNullOrWhiteSpace(input)) continue;

                if (input == "EXIT")
                {
                    _isRunning = false;
                    break;
                }

                if (_currentClient == null || !_currentClient.Connected)
                {
                    WriteLine("[ERROR] Клиент не подключен. Невозможно отправить команду.");
                    continue;
                }

                // Формируем и отправляем пакет с командой
                NetworkPacket commandPacket = new NetworkPacket
                {
                    Command = input,
                    ClientId = "SERVER_ADMIN",
                    Data = ""
                };

                SendJson(_currentClient, commandPacket);
                LogEvent("SERVER_ADMIN", "COMMAND_SENT", $"Отправлена команда {input}");
            }
        }
    }

    internal class Program
    {
        static void Main(string[] args)
        {
            // Убеждаемся, что база данных инициализирована
            using (var db = new LogContext())
            {
                db.Database.EnsureCreated();
            }

            // Запускаем сервер
            new Server().Start();
        }
    }
}