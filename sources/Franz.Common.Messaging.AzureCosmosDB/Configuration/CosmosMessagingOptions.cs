using System.ComponentModel.DataAnnotations;

namespace Franz.Common.Messaging.AzureCosmosDB.Configuration;

public sealed class CosmosMessagingOptions
{
  [Required] 
  public string ContainerName { get; set; } = "Messages";
  
  [Range(1, 365)] 
  public int RetentionDays { get; set; } = 7;
}