using System.Diagnostics;
using System.Text.Json;

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles();
app.MapGet("/api/tasks", GetTaskSummaries);
app.MapPost("/api/run", RunExerciseAsync);
app.Run();

static IEnumerable<TaskSummary> GetTaskSummaries()
{
    return ExerciseCatalog.All.Select(exercise => new TaskSummary(
        exercise.Id,
        exercise.Title,
        exercise.Description,
        exercise.Note,
        exercise.Example,
        exercise.Output,
        exercise.Starter,
        exercise.TestCases,
        exercise.Order));
}

static async Task<IResult> RunExerciseAsync(RunRequest request, CancellationToken cancellationToken)
{
    var exercise = ExerciseCatalog.All.FirstOrDefault(item => item.Id == request.TaskId);
    if (exercise is null || string.IsNullOrWhiteSpace(request.Code) || request.Code.Length > 20_000)
    {
        return Results.BadRequest(new { error = "Проверьте выбранное задание и код решения." });
    }

    // Give each run its own folder so generated projects never mix with one another.
    var temporaryFolder = Path.Combine(Path.GetTempPath(), $"codepad-{Guid.NewGuid():N}");
    Directory.CreateDirectory(temporaryFolder);

    try
    {
        await WriteRunnerProjectAsync(temporaryFolder, exercise, request.Code, cancellationToken);
        var result = await ExecuteRunnerAsync(temporaryFolder, cancellationToken);
        return Results.Ok(result);
    }
    catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
    {
        return Results.Ok(RunResponse.Failure("Время выполнения истекло. Проверьте, не зациклился ли код."));
    }
    finally
    {
        // Compilation can briefly hold files open, so cleanup is best-effort.
        try
        {
            Directory.Delete(temporaryFolder, recursive: true);
        }
        catch (IOException)
        {
            // Temporary files can be removed by the operating system later.
        }
        catch (UnauthorizedAccessException)
        {
            // Do not turn a completed exercise run into a server error because cleanup failed.
        }
    }
}

static async Task WriteRunnerProjectAsync(
    string folder,
    PracticeExercise exercise,
    string userCode,
    CancellationToken cancellationToken)
{
    const string projectFile = """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <OutputType>Exe</OutputType>
            <TargetFramework>net11.0</TargetFramework>
            <ImplicitUsings>enable</ImplicitUsings>
            <Nullable>enable</Nullable>
          </PropertyGroup>
        </Project>
        """;

    var projectPath = Path.Combine(folder, "Runner.csproj");
    var sourcePath = Path.Combine(folder, "Program.cs");
    var source = BuildRunnerSource(userCode, exercise.TestCalls);

    await File.WriteAllTextAsync(projectPath, projectFile, cancellationToken);
    await File.WriteAllTextAsync(sourcePath, source, cancellationToken);
}

static string BuildRunnerSource(string userCode, string testCalls)
{
    // The user's method is placed in Solution; generated checks call that stable class name.
    return $$"""
        using System.Text.Json;

        public static class Solution
        {
        {{userCode}}
        }

        internal static class Runner
        {
            private static void Main()
            {
                try
                {
                    var results = new List<object>();
        {{testCalls}}
                    Console.WriteLine("RESULT:" + JsonSerializer.Serialize(results));
                }
                catch (Exception error)
                {
                    Console.WriteLine("ERROR:" + error.Message);
                }
            }

            private static void Check<T>(
                List<object> results,
                T actual,
                T expected,
                int caseNumber,
                bool unordered = false)
            {
                if (unordered && actual is int[] actualValues && expected is int[] expectedValues)
                {
                    Array.Sort(actualValues);
                    Array.Sort(expectedValues);
                }

                var actualJson = JsonSerializer.Serialize(actual);
                var expectedJson = JsonSerializer.Serialize(expected);
                var passed = actualJson == expectedJson;
                var detail = passed
                    ? "Пройдено"
                    : $"Ожидалось {expectedJson}, получено {actualJson}.";

                results.Add(new
                {
                    ok = passed,
                    label = $"Проверка {caseNumber}",
                    detail,
                    actual = actualJson
                });
            }
        }
        """;
}

static async Task<RunResponse> ExecuteRunnerAsync(string folder, CancellationToken cancellationToken)
{
    using var process = new Process
    {
        StartInfo = CreateDotnetStartInfo(folder)
    };

    if (!process.Start())
    {
        return RunResponse.Failure("Не удалось запустить среду C#.");
    }

    // Read both output streams while the process runs to avoid filling a pipe buffer and hanging.
    var standardOutputTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
    var standardErrorTask = process.StandardError.ReadToEndAsync(cancellationToken);

    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
    timeout.CancelAfter(TimeSpan.FromSeconds(15));

    try
    {
        await process.WaitForExitAsync(timeout.Token);
    }
    catch (OperationCanceledException)
    {
        StopProcessTree(process);
        throw;
    }

    var standardOutput = await standardOutputTask;
    var standardError = await standardErrorTask;
    return ParseRunnerOutput(standardOutput, standardError);
}

static ProcessStartInfo CreateDotnetStartInfo(string folder)
{
    var startInfo = new ProcessStartInfo
    {
        FileName = "dotnet",
        WorkingDirectory = folder,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        UseShellExecute = false,
        CreateNoWindow = true
    };

    startInfo.ArgumentList.Add("run");
    startInfo.ArgumentList.Add("--project");
    startInfo.ArgumentList.Add("Runner.csproj");
    startInfo.ArgumentList.Add("--verbosity");
    startInfo.ArgumentList.Add("quiet");
    startInfo.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";

    return startInfo;
}

static void StopProcessTree(Process process)
{
    try
    {
        process.Kill(entireProcessTree: true);
    }
    catch (InvalidOperationException)
    {
        // The process may already have exited between the timeout and the kill request.
    }
    catch (System.ComponentModel.Win32Exception)
    {
        // The process may have exited or become unavailable before it could be stopped.
    }
}

static RunResponse ParseRunnerOutput(string standardOutput, string standardError)
{
    var resultLine = FindPrefixedLine(standardOutput, "RESULT:");
    if (resultLine is not null)
    {
        // The temporary runner emits camelCase JSON; use web defaults to map it to C# properties.
        var cases = JsonSerializer.Deserialize<List<TestResult>>(
            resultLine["RESULT:".Length..],
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        return new RunResponse(cases ?? [], null);
    }

    var runtimeError = FindPrefixedLine(standardOutput, "ERROR:");
    if (runtimeError is not null)
    {
        return RunResponse.Failure(runtimeError["ERROR:".Length..].Trim());
    }

    var compilerError = standardError
        .Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)
        .FirstOrDefault(line => line.Contains("error ", StringComparison.OrdinalIgnoreCase));

    return RunResponse.Failure(compilerError?.Trim() ?? "Не удалось запустить решение.");
}

static string? FindPrefixedLine(string text, string prefix)
{
    return text
        .Split('\n', StringSplitOptions.RemoveEmptyEntries)
        .Select(line => line.TrimEnd('\r'))
        .LastOrDefault(line => line.StartsWith(prefix, StringComparison.Ordinal));
}

sealed record RunRequest(string TaskId, string Code);

sealed record TaskSummary(
    string Id,
    string Title,
    string Description,
    string Note,
    string Example,
    string Output,
    string Starter,
    TestCaseDescription[] TestCases,
    int Order);

// The screen shows these values before running; their order matches the calls in TestCalls.
sealed record TestCaseDescription(string Input, string Expected);

sealed record TestResult(bool Ok, string Label, string Detail, string Actual);

sealed record RunResponse(List<TestResult> Cases, string? Error)
{
    public static RunResponse Failure(string error) => new([], error);
}

sealed record PracticeExercise(
    string Id,
    string Title,
    string Description,
    string Note,
    string Example,
    string Output,
    string Starter,
    TestCaseDescription[] TestCases,
    int Order,
    string TestCalls);

static class ExerciseCatalog
{
    public static readonly PracticeExercise[] All =
    [
        new(
            Id: "two-sum",
            Title: "Two Sum",
            Description: "Дан массив целых чисел nums и число target. Верните индексы двух значений, сумма которых равна target.",
            Note: "Решение ровно одно; нельзя использовать один элемент дважды. Порядок индексов не важен.",
            Example: "nums = [2, 7, 11, 15], target = 9",
            Output: "[0, 1]",
            Starter: """
                // Найдите индексы двух чисел с заданной суммой.
                public static int[] TwoSum(int[] nums, int target)
                {
                    // Напишите решение
                    return [];
                }
                """,
            TestCases:
            [
                new("nums = [2, 7, 11, 15], target = 9", "[0, 1]"),
                new("nums = [3, 2, 4], target = 6", "[1, 2]"),
                new("nums = [3, 3], target = 6", "[0, 1]")
            ],
            Order: 1,
            TestCalls: """
                Check(results, Solution.TwoSum([2, 7, 11, 15], 9), new[] { 0, 1 }, 1, unordered: true);
                Check(results, Solution.TwoSum([3, 2, 4], 6), new[] { 1, 2 }, 2, unordered: true);
                Check(results, Solution.TwoSum([3, 3], 6), new[] { 0, 1 }, 3, unordered: true);
                """),
        new(
            Id: "reverse-string",
            Title: "Reverse a String",
            Description: "Получив строку text, верните новую строку с символами в обратном порядке.",
            Note: "Пробелы и знаки препинания — тоже символы. Пустая строка остаётся пустой.",
            Example: "text = \"hello\"",
            Output: "\"olleh\"",
            Starter: """
                // Переверните строку.
                public static string ReverseString(string text)
                {
                    // Напишите решение
                    return "";
                }
                """,
            TestCases:
            [
                new("text = \"hello\"", "\"olleh\""),
                new("text = \"a b!\"", "\"!b a\""),
                new("text = \"\"", "\"\"")
            ],
            Order: 2,
            TestCalls: """
                Check(results, Solution.ReverseString("hello"), "olleh", 1);
                Check(results, Solution.ReverseString("a b!"), "!b a", 2);
                Check(results, Solution.ReverseString(""), "", 3);
                """),
        new(
            Id: "even-or-odd",
            Title: "Even or Odd",
            Description: "Для целого number верните строку «Even», если число делится на два без остатка, иначе «Odd».",
            Note: "Ноль — чётное число. Отрицательные числа тоже могут быть чётными или нечётными.",
            Example: "number = 7",
            Output: "\"Odd\"",
            Starter: """
                // Верните Even или Odd.
                public static string EvenOrOdd(int number)
                {
                    // Напишите решение
                    return "";
                }
                """,
            TestCases:
            [
                new("number = 7", "\"Odd\""),
                new("number = 0", "\"Even\""),
                new("number = -4", "\"Even\"")
            ],
            Order: 3,
            TestCalls: """
                Check(results, Solution.EvenOrOdd(7), "Odd", 1);
                Check(results, Solution.EvenOrOdd(0), "Even", 2);
                Check(results, Solution.EvenOrOdd(-4), "Even", 3);
                """),
        new(
            Id: "find-the-largest",
            Title: "Find the Largest",
            Description: "Для непустого массива nums верните его наибольшее число.",
            Note: "В массиве могут быть отрицательные числа и повторяющиеся значения.",
            Example: "nums = [3, 9, 2, 7]",
            Output: "9",
            Starter: """
                // Найдите максимум массива.
                public static int FindLargest(int[] nums)
                {
                    // Напишите решение
                    return 0;
                }
                """,
            TestCases:
            [
                new("nums = [3, 9, 2, 7]", "9"),
                new("nums = [-8, -3, -20]", "-3"),
                new("nums = [4]", "4")
            ],
            Order: 4,
            TestCalls: """
                Check(results, Solution.FindLargest([3, 9, 2, 7]), 9, 1);
                Check(results, Solution.FindLargest([-8, -3, -20]), -3, 2);
                Check(results, Solution.FindLargest([4]), 4, 3);
                """),
        new(
            Id: "count-vowels",
            Title: "Count Vowels",
            Description: "Для строки text верните число букв a, e, i, o и u в ней.",
            Note: "Учитывайте строчные и заглавные латинские гласные.",
            Example: "text = \"Hello\"",
            Output: "2",
            Starter: """
                // Посчитайте гласные a, e, i, o, u.
                public static int CountVowels(string text)
                {
                    // Напишите решение
                    return 0;
                }
                """,
            TestCases:
            [
                new("text = \"Hello\"", "2"),
                new("text = \"AEIOU\"", "5"),
                new("text = \"rhythm\"", "0")
            ],
            Order: 5,
            TestCalls: """
                Check(results, Solution.CountVowels("Hello"), 2, 1);
                Check(results, Solution.CountVowels("AEIOU"), 5, 2);
                Check(results, Solution.CountVowels("rhythm"), 0, 3);
                """),
        new(
            Id: "sum-an-array",
            Title: "Sum an Array",
            Description: "Для массива nums верните сумму всех значений.",
            Note: "Для пустого массива верните 0.",
            Example: "nums = [1, 2, 3]",
            Output: "6",
            Starter: """
                // Сложите значения массива.
                public static int SumArray(int[] nums)
                {
                    // Напишите решение
                    return 0;
                }
                """,
            TestCases:
            [
                new("nums = [1, 2, 3]", "6"),
                new("nums = []", "0"),
                new("nums = [-2, 3, -1]", "0")
            ],
            Order: 6,
            TestCalls: """
                Check(results, Solution.SumArray([1, 2, 3]), 6, 1);
                Check(results, Solution.SumArray([]), 0, 2);
                Check(results, Solution.SumArray([-2, 3, -1]), 0, 3);
                """)
    ];
}

