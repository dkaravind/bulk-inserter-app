using Bogus;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using System.Data;
using System.Diagnostics;

// Load configuration
var configuration = new ConfigurationBuilder()
    .SetBasePath(Directory.GetCurrentDirectory())
    .AddJsonFile("appsettings.json", optional: false, reloadOnChange: true)
    .Build();

var connectionString = configuration.GetConnectionString("DefaultConnection")!;
var totalRecords = configuration.GetValue<int>("BulkInsertSettings:TotalRecords");
var batchSize = configuration.GetValue<int>("BulkInsertSettings:BatchSize");
var delayBetweenBatches = configuration.GetValue<int>("BulkInsertSettings:DelayBetweenBatchesMs");

Console.WriteLine("=== Bulk Insert Application ===");
Console.WriteLine($"Total Records to Insert: {totalRecords:N0}");
Console.WriteLine($"Batch Size: {batchSize:N0}");
Console.WriteLine($"Delay Between Batches: {delayBetweenBatches}ms");
Console.WriteLine();

// Create table if it doesn't exist
await CreateTableIfNotExists(connectionString);

// Setup Bogus faker
var faker = new Faker<BulkInsertRecord>()
    .RuleFor(r => r.Id, f => f.Random.Int(1, 1000000))
    .RuleFor(r => r.MappingReference, f => f.Random.AlphaNumeric(20))
    .RuleFor(r => r.InvoiceNumber, f => f.Finance.Account(10))
    .RuleFor(r => r.InsertDate, f => f.Date.Between(DateTime.Now.AddYears(-2), DateTime.Now))
    .RuleFor(r => r.RegistrationNumber, f => f.Vehicle.Vin())
    .RuleFor(r => r.InvoiceReferenceNo, f => $"INV-{f.Random.AlphaNumeric(15)}");

// Track progress
var totalInserted = 0;
var batches = (int)Math.Ceiling((double)totalRecords / batchSize);
var stopwatch = Stopwatch.StartNew();

Console.WriteLine("Starting bulk insert...\n");

for (int batchNumber = 1; batchNumber <= batches; batchNumber++)
{
    var recordsInThisBatch = Math.Min(batchSize, totalRecords - totalInserted);
    
    // Generate fake data
    var records = faker.Generate(recordsInThisBatch);
    
    // Convert to DataTable for SqlBulkCopy
    var dataTable = ConvertToDataTable(records);
    
    // Perform bulk insert
    await BulkInsertAsync(connectionString, dataTable);
    
    totalInserted += recordsInThisBatch;
    
    // Display progress
    var percentage = (double)totalInserted / totalRecords * 100;
    var elapsed = stopwatch.Elapsed;
    var recordsPerSecond = totalInserted / elapsed.TotalSeconds;
    var estimatedTimeRemaining = TimeSpan.FromSeconds((totalRecords - totalInserted) / recordsPerSecond);
    
    Console.WriteLine($"Batch {batchNumber}/{batches} | " +
                      $"Inserted: {totalInserted:N0}/{totalRecords:N0} ({percentage:F2}%) | " +
                      $"Speed: {recordsPerSecond:N0} rec/sec | " +
                      $"ETA: {estimatedTimeRemaining:hh\\:mm\\:ss}");
    
    // Add delay to prevent overwhelming the server
    if (batchNumber < batches && delayBetweenBatches > 0)
    {
        await Task.Delay(delayBetweenBatches);
    }
}

stopwatch.Stop();

Console.WriteLine();
Console.WriteLine("=== Bulk Insert Completed ===");
Console.WriteLine($"Total Records Inserted: {totalInserted:N0}");
Console.WriteLine($"Total Time: {stopwatch.Elapsed:hh\\:mm\\:ss}");
Console.WriteLine($"Average Speed: {totalInserted / stopwatch.Elapsed.TotalSeconds:N0} records/second");

static async Task CreateTableIfNotExists(string connectionString)
{
    var createTableSql = @"
        IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'BulkInsert')
        BEGIN
            CREATE TABLE BulkInsert (
                id INT NOT NULL,
                MappingReference NVARCHAR(50),
                InvoiceNumber NVARCHAR(50),
                InsertDate DATETIME NOT NULL,
                RegistrationNumber NVARCHAR(50),
                InvoiceReferenceNo NVARCHAR(50)
            );
            
            CREATE CLUSTERED INDEX IX_BulkInsert_id ON BulkInsert(id);
        END";
    
    using var connection = new SqlConnection(connectionString);
    await connection.OpenAsync();
    
    using var command = new SqlCommand(createTableSql, connection);
    await command.ExecuteNonQueryAsync();
    
    Console.WriteLine("Table 'BulkInsert' verified/created successfully.\n");
}

static DataTable ConvertToDataTable(List<BulkInsertRecord> records)
{
    var table = new DataTable();
    table.Columns.Add("id", typeof(int));
    table.Columns.Add("MappingReference", typeof(string));
    table.Columns.Add("InvoiceNumber", typeof(string));
    table.Columns.Add("InsertDate", typeof(DateTime));
    table.Columns.Add("RegistrationNumber", typeof(string));
    table.Columns.Add("InvoiceReferenceNo", typeof(string));
    
    foreach (var record in records)
    {
        table.Rows.Add(
            record.Id,
            record.MappingReference,
            record.InvoiceNumber,
            record.InsertDate,
            record.RegistrationNumber,
            record.InvoiceReferenceNo
        );
    }
    
    return table;
}

static async Task BulkInsertAsync(string connectionString, DataTable dataTable)
{
    using var connection = new SqlConnection(connectionString);
    await connection.OpenAsync();
    
    using var bulkCopy = new SqlBulkCopy(connection)
    {
        DestinationTableName = "BulkInsert",
        BatchSize = dataTable.Rows.Count,
        BulkCopyTimeout = 600 // 10 minutes timeout
    };
    
    // Map columns
    bulkCopy.ColumnMappings.Add("id", "id");
    bulkCopy.ColumnMappings.Add("MappingReference", "MappingReference");
    bulkCopy.ColumnMappings.Add("InvoiceNumber", "InvoiceNumber");
    bulkCopy.ColumnMappings.Add("InsertDate", "InsertDate");
    bulkCopy.ColumnMappings.Add("RegistrationNumber", "RegistrationNumber");
    bulkCopy.ColumnMappings.Add("InvoiceReferenceNo", "InvoiceReferenceNo");
    
    await bulkCopy.WriteToServerAsync(dataTable);
}

// Record class
public class BulkInsertRecord
{
    public int Id { get; set; }
    public string MappingReference { get; set; } = string.Empty;
    public string InvoiceNumber { get; set; } = string.Empty;
    public DateTime InsertDate { get; set; }
    public string RegistrationNumber { get; set; } = string.Empty;
    public string InvoiceReferenceNo { get; set; } = string.Empty;
}
