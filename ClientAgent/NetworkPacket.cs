using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace ClientAgent
{
    public class NetworkPacket
    {
        [JsonPropertyName("command")]
        public string Command { get; set; }

        [JsonPropertyName("data")]
        public string Data { get; set; }

        [JsonPropertyName("timestamp")]
        public DateTime Timestamp { get; set; } = DateTime.UtcNow;

        [JsonPropertyName("clientId")]
        public string ClientId { get; set; }

        public override string ToString()
        {
            return $"[{Timestamp:HH:mm:ss}] Command: {Command}, Client: {ClientId}, Data: {Data ?? "(None)"}";
        }
    }

}
