using System;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Reflection.Metadata;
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
                else
                {
                    client.Close();
                    Environment.Exit(0);
                }
               
            }
        }

        private void StartListening()
        {
            while (_client != null && _client.Connected)
            {
                NetworkPacket receivedPacket = ReceiveJson();

                // Если receivedPacket == null, значит соединение разорвано (сервер отключился или сеть пропала)
                if (receivedPacket == null)
                {
                    WriteLine("[INFO] Сервер закрыл соединение или произошел разрыв. Завершение работы клиента.");
                    _client.Close();

                    // ЭТА СТРОКА ПОЛНОСТЬЮ ЗАКРЫВАЕТ ПРОГРАММУ
                    Environment.Exit(0);
                }

                HandleIncomingData(receivedPacket);
            }
        }

        private void HandleIncomingData(NetworkPacket packet)
        {
            [DllImport("user32.dll")]
            static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
            [DllImport("kernel32.dll")]
            static extern IntPtr GetConsoleWindow();
            [DllImport("user32.dll", CharSet = CharSet.Auto)]
            static extern int MessageBox(IntPtr hWnd, string lpText, string lpCaption, uint uType);

            switch (packet.Command.Split(' ')[0])
            {
                case "lock":
                    string lockResult = LockPC();
                    SendJson(new NetworkPacket
                    {
                        Command = "STATUS_OK",
                        Data = lockResult
                    });
                    break;
                case "status":
                    string idleTime = GetIdleTime();
                    SendJson(new NetworkPacket
                    {
                        Command = "STATUS_OK",
                        Data = idleTime
                    });
                    break;
                case "sd":
                    Process.Start("shutdown", "/s /t 10");
                    SendJson(new NetworkPacket
                    {
                        Command = "STATUS_OK",
                        Data = "Выключение запланировано через 10 секунд."
                    });
                    break;
                case "rb":
                    Process.Start("shutdown", "/r /t 10");
                    SendJson(new NetworkPacket
                    {
                        Command = "STATUS_OK",
                        Data = "Выключение запланировано через 10 секунд."
                    });
                    break;
                case "close":
                    SendJson(new NetworkPacket
                    {
                        Command = "CLIENT_DISCONNECTING",
                        Data = "Клиент закрывает соединение."
                    });
                    _client?.Close();
                    Environment.Exit(0);
                    break;
                case "show":
                    SendJson(new NetworkPacket
                    {
                        Command = "WINDOW_SHOWN",
                        Data = "Окно клиента показано."
                    });
                    ShowWindow(GetConsoleWindow(), 1);
                    break;
                case "hide":
                    SendJson(new NetworkPacket
                    {
                        Command = "WINDOW_HIDDEN",
                        Data = "Окно клиента скрыто."
                    });
                    ShowWindow(GetConsoleWindow(), 0);
                    break;
                case "msg":
                    SendJson(new NetworkPacket
                    {
                        Command = "MESSAGE_SENT",
                        Data = "Сообщение отправлено клиенту."
                    });
                    string msg = packet.Command.Substring(3);                   
                    MessageBox(0, msg, "Сообщение от сервера", 0);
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
                // Используем StreamReader для чтения текстовых данных
                using (var reader = new StreamReader(stream, Encoding.UTF8, false, 4096, true))
                {
                    // Читаем до символа новой строки (\n), который Сервер добавляет при отправке
                    string jsonString = reader.ReadLine();

                    if (string.IsNullOrEmpty(jsonString))
                    {
                        // Если строка пуста, это означает, что сокет закрыт удаленной стороной.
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
        [DllImport("kernel32.dll")]
        static extern IntPtr GetConsoleWindow();
        [DllImport("user32.dll")]
        static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);



        // Константа для ShowWindow, обозначающая скрытие окна
        const int SW_HIDE = 0;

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
            IntPtr handle = GetConsoleWindow();

            IPAddress serverIp = null;
            int serverPort = 0;
            char usePreset = 'n';

            if (File.Exists("preset.txt"))
            {
                try
                {
                    string defIp = File.ReadAllText("preset.txt").Split(' ')[0];
                    string defPort = File.ReadAllText("preset.txt").Split(' ')[1];

                    WriteLine($"Обнаружен пресет с ip {defIp} и портом {defPort}\nХотите использовать его?(y/n)");

                    usePreset = ReadKey().KeyChar;

                    if (usePreset == 'y')
                    {
                        serverIp = IPAddress.Parse(defIp);
                        serverPort = int.Parse(defPort);
                    }
                }
                catch
                {
                }
            }

            // 1. Запрос и проверка IP-адреса
            while (serverIp == null)
            {
                Write("\n1. Введите IP-адрес Сервера: ");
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
            while (serverPort == 0)
            {
                serverPort = PromptForInt("2. Введите Порт Сервера (например, 8888): ", 1, 65535);
            }
            try
            {
                if (usePreset != 'y')
                {
                    WriteLine($"Хотите сохранить в пресет данные ip: {serverIp.ToString()} port: {serverPort.ToString()}?(y/n)");
                    char savePreset = ReadKey().KeyChar;

                    if (savePreset == 'y')
                    {
                        File.WriteAllText("preset.txt", $"{serverIp.ToString()} {serverPort.ToString()}");
                    }
                }

                // Скрывает окно консоли
                ShowWindow(handle, SW_HIDE);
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
