using System.Text.Json.Serialization;

namespace Publisher_CRM.Models
{
    public class BcCustomerResponse
    {
        [JsonPropertyName("value")]
        public List<BcCustomerDto> Value { get; set; } = new();
    }

    public class BcCustomerDto
    {
        [JsonPropertyName("No")]
        public string? No { get; set; }

        [JsonPropertyName("Name")]
        public string? Name { get; set; }

        [JsonPropertyName("Address")]
        public string? Address { get; set; }

        [JsonPropertyName("Address_2")]
        public string? Address_2 { get; set; }

        [JsonPropertyName("Country_Region_Code")]
        public string? Country_Region_Code { get; set; }

        [JsonPropertyName("State_Code")]
        public string? State_Code { get; set; }

        [JsonPropertyName("City")]
        public string? City { get; set; }

        [JsonPropertyName("Post_Code")]
        public string? Post_Code { get; set; }

        [JsonPropertyName("E_Mail")]
        public string? E_Mail { get; set; }

        [JsonPropertyName("Customer_Relationship")]
        public string? Customer_Relationship { get; set; }

        [JsonPropertyName("Phone_No")]
        public string? Phone_No { get; set; }

        [JsonPropertyName("Mobile_Phone_No")]
        public string? Mobile_Phone_No { get; set; }

        [JsonPropertyName("Salesperson_Code")]
        public string? Salesperson_Code { get; set; }

        [JsonPropertyName("Location_Code")]
        public string? Location_Code { get; set; }

        [JsonPropertyName("P_A_N_No")]
        public string? P_A_N_No { get; set; }

        [JsonPropertyName("GST_Registration_No")]
        public string? GST_Registration_No { get; set; }
    }
}