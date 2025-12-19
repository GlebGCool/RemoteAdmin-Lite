using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore.Query;
using System.Text.RegularExpressions;
using static Microsoft.EntityFrameworkCore.DbLoggerCategory.Database;

namespace ServerApp
{
    public class Server
    {
        private const int Port = 45000;
        private static readonly IPAddress LocalIp = IPAddress.Any;

        private TcpListener _listener;
        private bool _isRunning = true;
        private List<TcpClient> ClientList = new List<TcpClient>();



        // ФУНКЦИИ-ПОМОЩНИКИ ДЛЯ СЕТИ И JSON

        // Отправляет пакет в формате JSON через сетевой поток.
        private static void SendJson(TcpClient client, NetworkPacket packet)
        {
            try
            {
                string jsonString = JsonSerializer.Serialize(packet);
                byte[] data = Encoding.UTF8.GetBytes(jsonString + "\n"); // Добавляем разделитель

                NetworkStream stream = client.GetStream();
                stream.Write(data, 0, data.Length);
                Console.WriteLine($"[SERVER->CLIENT] Отправлена команда: {packet.Command}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Ошибка при отправке JSON: {ex.Message}");
            }
        }

        // Принимает пакет в формате JSON из сетевого потока.
        private static NetworkPacket ReceiveJson(TcpClient client)
        {
            NetworkStream stream = client.GetStream();
            // StreamReader для обработки байтов в текст
            using (var reader = new System.IO.StreamReader(stream, Encoding.UTF8, false, 4096, true))
            {
                // Читаем до символа новой строки
                string jsonString = reader.ReadLine();
                if (string.IsNullOrEmpty(jsonString)) return null;

                // Десериализация
                return JsonSerializer.Deserialize<NetworkPacket>(jsonString);
            }
        }

        // ФУНКЦИИ-ПОМОЩНИКИ ДЛЯ EF CORE

        // Сохраняет событие в базу данных.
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
                    Console.WriteLine($"[DB] Лог сохранен: {type} от {clientId}");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Ошибка при записи в БД: {ex.Message}");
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
                Console.WriteLine($"Сервер запущен. Ожидание подключения.");

                while (_isRunning)
                {
                    // Асинхронное ожидание клинета
                    if (_listener.Pending())
                    {
                        TcpClient client = _listener.AcceptTcpClient();
                        Console.WriteLine("[INFO] Клиент подключен.");

                        if(client != null)
                            ClientList.Add(client);

                        // Обработка нового клиента в отдельном потоке
                        Thread clientThread = new Thread(() => HandleClient(client));
                        clientThread.IsBackground = true; // Поток завершится при закрытии программы
                        clientThread.Start();

                        // Логируем успешное подключение
                        LogEvent("SERVER", "CONNECTION", $"Новый клиент подключен с {client.Client.RemoteEndPoint}");
                        client = null;
                    }
                    Thread.Sleep(100);
                }
            }
            catch (SocketException e)
            {
                Console.WriteLine($"SocketException: {e.Message}");
            }
            finally
            {
                _listener?.Stop();
            }
        }

        // Поток обработки клиента: принимает сообщения и отвечает.
        private void HandleClient(TcpClient client)
        {
            try
            { 
                while (client.Connected)
                {
                    // Получение пакета от клиента
                    NetworkPacket receivedPacket = ReceiveJson(client);

                    if (receivedPacket == null) continue;

                    Console.WriteLine($"[CLIENT->SERVER] Получен пакет: {receivedPacket}");
                    LogEvent(receivedPacket.ClientId, receivedPacket.Command, receivedPacket.Data); // Логирование

                    if (receivedPacket.Command == "STATUS_UPDATE")
                    {
                        Console.WriteLine($"\t-- Статус ПК ({receivedPacket.ClientId}): {receivedPacket.Data}");
                    }
                }
            }
            catch (Exception ex)
            {
                // Если клиент отключился или произошла ошибка чтения
                Console.WriteLine($"[WARNING] Клиент отключился или ошибка: {ex.Message}");
                LogEvent("SERVER", "DISCONNECT", $"Клиент отключился.");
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
            Console.WriteLine("\nВведите команду для отправки клиенту (help для списка команд):");
            Console.WriteLine("-------------------------------------------------------");

            Console.Write("> ");
            while (_isRunning)
            {
                Thread.Sleep(100);
                string input = Console.ReadLine();
                TcpClient curClient = null;

                if (input != "lscli" && input != "help" && input != "exit")
                {
                    foreach (var clients in ClientList)
                    {
                        if (input.Split(' ')[0] == clients.Client.RemoteEndPoint.ToString().Split(':')[0])
                        {
                            curClient = clients;
                        }

                    }

                    if (curClient == null)
                    {
                        Console.WriteLine("Ошибка: клиент с данным IP не найден.");
                        continue;
                    }
                }

                if (string.IsNullOrWhiteSpace(input)) continue;

                switch (input)
                {
                    case "exit":
                        _isRunning = false;
                        break;
                    case "lscli":
                        foreach (var item in ClientList)
                        {
                            Console.WriteLine(item.Client.RemoteEndPoint);
                        }
                        continue;
                    case "help":
                        Console.WriteLine("\nlock - открыть экран блокировки." +
                                        "\nsd - выключить ПК." +
                                        "\nrb - перезагрузить ПК." +
                                        "\nstatus - получить время от последнего выключения ПК." +
                                        "\nlscli - получить список подключённых клиентов." +
                                        "\nПоследующие команды требуют указания IP клиента перед ними(ex: 127.0.0.1 cls - закрывает соединение с клиентом)" +
                                        "\nclose - закрыть соединение с клиентом." +
                                        "\nshow - показать окно программы на устройстве клиента" +
                                        "\nhide - скрыть окно программы на устройстве клиента" +
                                        "\nmsg - открыть messagebox на устройстве клиента с указанным текстом");
                        continue;

                }
                if (curClient == null || !curClient.Connected)
                {
                    Console.WriteLine("[ERROR] Клиент не подключен. Невозможно отправить команду.");
                    continue;
                }

                string com = string.Empty;

                if(input.Split(' ')[1] != "msg")
                    com = input.Split(" ")[1];

                else
                    com = input.Substring(input.IndexOf(" ") + 1);

                // Формирует и отправляет пакет с командой
                NetworkPacket commandPacket = new NetworkPacket
                {
                    Command = com,
                    ClientId = "SERVER_ADMIN",
                    Data = ""
                };

                SendJson(curClient, commandPacket);
                LogEvent("SERVER_ADMIN", "COMMAND_SENT", $"Отправлена команда {input}");

                if(com == "close")
                {
                    ClientList.Remove(curClient);
                }

                input = string.Empty;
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