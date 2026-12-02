using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Publisher_CRM.Models
{
    public class BcSalespersonResponse
    {
        [JsonPropertyName("value")]
        public List<BcSalespersonDto> Value { get; set; } = new();
    }

    public class BcSalespersonDto
    {
        [JsonPropertyName("Code")]
        public string? Code { get; set; }

        [JsonPropertyName("Name_2")]
        public string? Name2 { get; set; }

        [JsonPropertyName("E_Mail")]
        public string? Email { get; set; }

        [JsonPropertyName("Phone_No")]
        public string? PhoneNo { get; set; }
    }
}