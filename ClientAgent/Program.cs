using System;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using static System.Console;

namespace ClientAgent
{
    [StructLayout(LayoutKind.Sequential)]
    public struct LASTINPUTINFO
    {
        // Размер структуры в байтах.
        public uint cbSize;
        // Время последнего ввода в миллисекундах.
        public uint dwTime;
    }
    public class Client
    {

        private readonly int _port;
        private readonly IPAddress _serverIp;
        TcpClient _client;
        private readonly string ClientId = Environment.MachineName;


        public Client(IPAddress serverIp, int port)
        {
            _serverIp = serverIp;
            _port = port;
        }


        public void Start()
        {
            IPEndPoint serverEP = new IPEndPoint(_serverIp, _port);
            WriteLine($"--- Client Agent (ID: {ClientId}) Started, connecting to {serverEP} ---");

            while (true)
            {
                TcpClient client = new TcpClient();
                try
                {

                    client.Connect(serverEP);
                    WriteLine($"[Client] Connected to server at {serverEP}");

                }
                catch (Exception ex)
                {
                    Thread.Sleep(5000);
                }
                
                if (client.Connected)
                {
                    _client = client;
                    SendJson(new NetworkPacket
                    {
                        Command = "CLIENT_CONNECTED",
                        Data = "Client connected successfully."
                    });

                    Thread listenThread = new Thread(StartListening);
                    listenThread.Start();
                    listenThread.Join();
                }
               
            }
        }

        private void StartListening()
        {
            while(_client != null && _client.Connected)
            {
                NetworkPacket receivedPacket = ReceiveJson();

                if (receivedPacket == null)
                {
                    WriteLine("[INFO] Сервер закрыл соединение или получены неверные данные.");
                    _client.Close();
                    break;
                }
                
                HandleIncomingData(receivedPacket);
            }
        }

        private void HandleIncomingData(NetworkPacket packet)
        {
            switch(packet.Command)
            {
                case "LOCK_PC":
                    string lockResult = LockPC();
                    SendJson(new NetworkPacket
                    {
                        Command = "STATUS_OK",
                        Data = lockResult
                    });
                    break;
                case "GET_STATUS":
                    string idleTime = GetIdleTime();
                    SendJson(new NetworkPacket
                    {
                        Command = "STATUS_OK",
                        Data = idleTime
                    });
                    break;
                case "SHUTDOWN":
                    Process.Start("shutdown", "/s /t 10");
                    SendJson(new NetworkPacket
                    {
                        Command = "STATUS_OK",
                        Data = "Выключение запланировано через 10 секунд."
                    });
                    break;
                case "REBOOT":
                    Process.Start("shutdown", "/r /t 10");
                    SendJson(new NetworkPacket
                    {
                        Command = "STATUS_OK",
                        Data = "Выключение запланировано через 10 секунд."
                    });
                    break;
                default:
                    WriteLine($"[WARNING] Неизвестная команда: {packet.Command}");
                    break;
            }
        }

        [DllImport("user32.dll")]
        public static extern bool LockWorkStation();
        [DllImport("user32.dll")]
        public static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

        public static string LockPC()
        {
            try
            {
                if (LockWorkStation())
                    return "Successfully locked the PC.";
                return "Failed to lock the PC.";
            }
            catch (Exception ex)
            {
                return $"Error locking the PC: {ex.Message}";
            }
        }

        public static string GetIdleTime()
        {
            LASTINPUTINFO lastInputInfo = new LASTINPUTINFO();
            lastInputInfo.cbSize = (uint)Marshal.SizeOf(lastInputInfo);

            if (GetLastInputInfo(ref lastInputInfo))
            {
                uint idleTimeMilliseconds = (uint)Environment.TickCount - lastInputInfo.dwTime;

                int idleTimeSeconds = (int)(idleTimeMilliseconds / 1000);

                return $"System idle for {idleTimeSeconds} seconds.";
            }
            else
            {
                return "Failed to retrieve last input info.";
            }
        }

        private void SendJson(NetworkPacket packet)
        {
            // Устанавливаем ID клиента перед отправкой
            packet.ClientId = Environment.MachineName;

            if (_client == null || !_client.Connected)
            {
                WriteLine("[ERROR] Не удалось отправить JSON: клиент не подключен.");
                return;
            }

            try
            {
                // Сериализация объекта NetworkPacket в JSON-строку
                string jsonString = JsonSerializer.Serialize(packet);
                // Преобразование строки в массив байтов, добавляя разделитель строки (\n)
                byte[] data = Encoding.UTF8.GetBytes(jsonString + "\n");

                NetworkStream stream = _client.GetStream();
                stream.Write(data, 0, data.Length);
                WriteLine($"[CLIENT->SERVER] Отправлен ответ: {packet.Command}");
            }
            catch (Exception ex)
            {
                WriteLine($"[ERROR] Ошибка при отправке JSON: {ex.Message}. Соединение разорвано.");
                _client?.Close();
            }
        }

        /// <summary>
        /// Принимает пакет в формате JSON от Сервера.
        /// </summary>
        private NetworkPacket ReceiveJson()
        {
            if (_client == null || !_client.Connected) return null;

            try
            {
                NetworkStream stream = _client.GetStream();
                // Используем StreamReader для надежного чтения текстовых данных
                using (var reader = new StreamReader(stream, Encoding.UTF8, false, 4096, true))
                {
                    // Читаем до символа новой строки (\n), который Сервер добавляет при отправке
                    string jsonString = reader.ReadLine();

                    if (string.IsNullOrEmpty(jsonString))
                    {
                        // Если строка пуста, это часто означает, что сокет закрыт удаленной стороной.
                        return null;
                    }

                    // Десериализация JSON-строки обратно в объект NetworkPacket
                    return JsonSerializer.Deserialize<NetworkPacket>(jsonString);
                }
            }
            catch (IOException) // Возникает при разрыве соединения или ошибке чтения
            {
                WriteLine("[INFO] Соединение с Сервером разорвано.");
                _client?.Close();
                return null;
            }
            catch (JsonException ex) // Ошибка десериализации (неверный формат данных)
            {
                WriteLine($"[ERROR] Ошибка десериализации JSON: {ex.Message}");
                return null;
            }
            catch (Exception ex)
            {
                WriteLine($"[ERROR] Общая ошибка при приеме данных: {ex.Message}");
                _client?.Close();
                return null;
            }
        }
    }


    internal class Program
    {
        static int PromptForInt(string prompt, int minValue, int maxValue)
        {
            int result = 0;
            while (true)
            {
                Write(prompt);
                string input = ReadLine();

                if (int.TryParse(input, out result) && result >= minValue && result <= maxValue)
                {
                    return result;
                }

                WriteLine($"ERROR: Некорректное значение. Пожалуйста, введите число от {minValue} до {maxValue}.");
            }
        }
        static void Main(string[] args)
        {
            IPAddress serverIp = null;
            int serverPort = 0;

            // 1. Запрос и проверка IP-адреса
            while (serverIp == null)
            {
                Write("1. Введите IP-адрес Сервера: ");
                string ipString = ReadLine();

                if (IPAddress.TryParse(ipString, out IPAddress parsedIp))
                {
                    serverIp = parsedIp;
                }
                else
                {
                    WriteLine($"ERROR: Некорректный IP-адрес. Попробуйте снова.");
                }
            }

            // 2. Запрос и проверка Порта
            serverPort = PromptForInt("2. Введите Порт Сервера (например, 8888): ", 1, 65535);

            try
            {
                // 3. Создаем экземпляр клиента и запускаем
                new Client(serverIp, serverPort).Start();
            }
            catch (Exception ex)
            {
                WriteLine($"Критическая ошибка приложения: {ex.Message}");
            }
        }
    }
}
