using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;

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
        ExerciseCatalog.CreateTestCases(exercise),
        exercise.Order));
}

static async Task<IResult> RunExerciseAsync(RunRequest request, CancellationToken cancellationToken)
{
    var exercise = ExerciseCatalog.All.FirstOrDefault(item => item.Id == request.TaskId);
    if (exercise is null || string.IsNullOrWhiteSpace(request.Code) || request.Code.Length > 20_000 ||
        request.TestCases is null || request.TestCases.Length is < 3 or > 18)
    {
        return Results.BadRequest(new { error = "Проверьте выбранное задание и код решения." });
    }

    // Give each run its own folder so generated projects never mix with one another.
    var temporaryFolder = Path.Combine(Path.GetTempPath(), $"codepad-{Guid.NewGuid():N}");
    Directory.CreateDirectory(temporaryFolder);

    try
    {
        var testCalls = ExerciseCatalog.BuildTestCalls(exercise, request.TestCases);
        await WriteRunnerProjectAsync(temporaryFolder, request.Code, testCalls, cancellationToken);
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
    string userCode,
    string testCalls,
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
    var source = BuildRunnerSource(userCode, testCalls);

    await File.WriteAllTextAsync(projectPath, projectFile, cancellationToken);
    await File.WriteAllTextAsync(sourcePath, source, cancellationToken);
}

static string BuildRunnerSource(string userCode, string testCalls)
{
    // The user's method is placed in Solution; generated checks call that stable class name.
    return $$"""
        using System.Diagnostics;
        using System.Text.Json;

        public static class Solution
        {
        {{userCode}}
        }

        internal static class Runner
        {
            private const int BenchmarkIterations = 100;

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
                Func<T> runUserSolution,
                Func<T> runReferenceSolution,
                int caseNumber,
                bool unordered = false)
            {
                // Warm up both methods once so JIT startup does not dominate the measurement.
                runUserSolution();
                runReferenceSolution();

                var referenceStart = Stopwatch.GetTimestamp();
                T expected = default!;
                for (var iteration = 0; iteration < BenchmarkIterations; iteration++)
                {
                    expected = runReferenceSolution();
                }
                var referenceTicks = Stopwatch.GetTimestamp() - referenceStart;

                var userStart = Stopwatch.GetTimestamp();
                T actual = default!;
                for (var iteration = 0; iteration < BenchmarkIterations; iteration++)
                {
                    actual = runUserSolution();
                }
                var userTicks = Stopwatch.GetTimestamp() - userStart;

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
                    actual = actualJson,
                    expected = expectedJson,
                    userMicroseconds = ToMicroseconds(userTicks),
                    referenceMicroseconds = ToMicroseconds(referenceTicks)
                });
            }

            private static double ToMicroseconds(long ticks) =>
                ticks * 1_000_000d / Stopwatch.Frequency / BenchmarkIterations;

            private static int[] ReferenceTwoSum(int[] numbers, int target)
            {
                for (var first = 0; first < numbers.Length; first++)
                {
                    for (var second = first + 1; second < numbers.Length; second++)
                    {
                        if (numbers[first] + numbers[second] == target) return [first, second];
                    }
                }
                return [];
            }

            private static string ReferenceReverseString(string text) =>
                new string(text.Reverse().ToArray());

            private static string ReferenceEvenOrOdd(int number) =>
                number % 2 == 0 ? "Even" : "Odd";

            private static int ReferenceFindLargest(int[] numbers) => numbers.Max();

            private static int ReferenceCountVowels(string text) =>
                text.Count(character => "aeiouAEIOU".Contains(character));

            private static int ReferenceSumArray(int[] numbers) => numbers.Sum();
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

sealed record RunRequest(string TaskId, string Code, TestCaseDescription[]? TestCases);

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

sealed record TestCaseInput(
    string Display,
    int[]? Numbers = null,
    int? Target = null,
    string? Text = null,
    int? Number = null);

sealed record TestCaseDescription(
    string Input,
    string? Expected,
    int[]? Numbers = null,
    int? Target = null,
    string? Text = null,
    int? Number = null);

sealed record TestResult(
    [property: JsonPropertyName("ok")] bool Ok,
    [property: JsonPropertyName("label")] string Label,
    [property: JsonPropertyName("detail")] string Detail,
    [property: JsonPropertyName("actual")] string Actual,
    [property: JsonPropertyName("expected")] string Expected,
    [property: JsonPropertyName("userMicroseconds")] double UserMicroseconds,
    [property: JsonPropertyName("referenceMicroseconds")] double ReferenceMicroseconds);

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
    TestCaseInput[] BaseCases,
    int Order);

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
            BaseCases:
            [
                new("nums = [2, 7, 11, 15], target = 9", [2, 7, 11, 15], 9),
                new("nums = [3, 2, 4], target = 6", [3, 2, 4], 6),
                new("nums = [3, 3], target = 6", [3, 3], 6)
            ],
            Order: 1),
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
            BaseCases:
            [
                new("text = \"hello\"", Text: "hello"),
                new("text = \"a b!\"", Text: "a b!"),
                new("text = \"\"", Text: "")
            ],
            Order: 2),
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
            BaseCases:
            [
                new("number = 7", Number: 7),
                new("number = 0", Number: 0),
                new("number = -4", Number: -4)
            ],
            Order: 3),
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
            BaseCases:
            [
                new("nums = [3, 9, 2, 7]", [3, 9, 2, 7]),
                new("nums = [-8, -3, -20]", [-8, -3, -20]),
                new("nums = [4]", [4])
            ],
            Order: 4),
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
            BaseCases:
            [
                new("text = \"Hello\"", Text: "Hello"),
                new("text = \"AEIOU\"", Text: "AEIOU"),
                new("text = \"rhythm\"", Text: "rhythm")
            ],
            Order: 5),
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
            BaseCases:
            [
                new("nums = [1, 2, 3]", [1, 2, 3]),
                new("nums = []", []),
                new("nums = [-2, 3, -1]", [-2, 3, -1])
            ],
            Order: 6)
    ];

    public static TestCaseDescription[] CreateTestCases(PracticeExercise exercise)
    {
        var inputs = exercise.BaseCases.Concat(CreateRandomCases(exercise.Id));

        return inputs
            .Select((input, index) => new TestCaseDescription(
                input.Display,
                index < exercise.BaseCases.Length
                    ? JsonSerializer.Serialize(GetExpectedValue(exercise.Id, input))
                    : null,
                input.Numbers,
                input.Target,
                input.Text,
                input.Number))
            .ToArray();
    }

    public static string BuildTestCalls(PracticeExercise exercise, TestCaseDescription[] testCases)
    {
        return string.Join(
            Environment.NewLine,
            testCases.Select((testCase, index) => BuildTestCall(exercise.Id, testCase, index + 1)));
    }

    private static IEnumerable<TestCaseInput> CreateRandomCases(string taskId)
    {
        var random = Random.Shared;
        var count = random.Next(5, 16);

        for (var index = 0; index < count; index++)
        {
            yield return taskId switch
            {
                "two-sum" => CreateTwoSumCase(random),
                "reverse-string" => CreateTextCase(random),
                "even-or-odd" => CreateNumberCase(random),
                "find-the-largest" => CreateArrayCase(random),
                "count-vowels" => CreateTextCase(random),
                "sum-an-array" => CreateArrayCase(random),
                _ => throw new InvalidOperationException("Неизвестный тип задания.")
            };
        }
    }

    private static TestCaseInput CreateTwoSumCase(Random random)
    {
        var numbers = new int[random.Next(10, 101)];
        for (var index = 0; index < numbers.Length; index++)
        {
            // Large filler values leave exactly one pair that can reach the target.
            numbers[index] = random.Next(1_000, 100_000);
        }

        var firstIndex = random.Next(numbers.Length);
        var secondIndex = random.Next(numbers.Length - 1);
        if (secondIndex >= firstIndex) secondIndex++;

        var firstValue = random.Next(1, 50);
        var secondValue = random.Next(100, 150);
        numbers[firstIndex] = firstValue;
        numbers[secondIndex] = secondValue;
        var target = firstValue + secondValue;

        return new TestCaseInput(
            $"nums = {JsonSerializer.Serialize(numbers)}, target = {target}",
            numbers,
            target);
    }

    private static TestCaseInput CreateArrayCase(Random random)
    {
        var numbers = Enumerable.Range(0, random.Next(10, 101))
            .Select(_ => random.Next(-100, 101))
            .ToArray();
        return new TestCaseInput($"nums = {JsonSerializer.Serialize(numbers)}", numbers);
    }

    private static TestCaseInput CreateTextCase(Random random)
    {
        const string alphabet = "abcdefghijklmnopqrstuvwxyz";
        var text = new string(Enumerable.Range(0, random.Next(10, 101))
            .Select(_ => alphabet[random.Next(alphabet.Length)])
            .ToArray());
        return new TestCaseInput($"text = {JsonSerializer.Serialize(text)}", Text: text);
    }

    private static TestCaseInput CreateNumberCase(Random random)
    {
        var number = random.Next(-1_000_000, 1_000_001);
        return new TestCaseInput($"number = {number}", Number: number);
    }

    private static object GetExpectedValue(string taskId, TestCaseInput input)
    {
        return taskId switch
        {
            "two-sum" => FindTwoSum(RequireNumbers(input), RequireTarget(input)),
            "reverse-string" => new string(RequireText(input).Reverse().ToArray()),
            "even-or-odd" => RequireNumber(input) % 2 == 0 ? "Even" : "Odd",
            "find-the-largest" => RequireNumbers(input).Max(),
            "count-vowels" => RequireText(input).Count(character => "aeiouAEIOU".Contains(character)),
            "sum-an-array" => RequireNumbers(input).Sum(),
            _ => throw new InvalidOperationException("Неизвестный тип задания.")
        };
    }

    private static string BuildTestCall(string taskId, TestCaseDescription testCase, int caseNumber)
    {
        var input = new TestCaseInput(
            testCase.Input,
            testCase.Numbers,
            testCase.Target,
            testCase.Text,
            testCase.Number);
        return taskId switch
        {
            "two-sum" => $"Check(results, () => Solution.TwoSum({FormatArray(RequireNumbers(input))}, {RequireTarget(input)}), () => ReferenceTwoSum({FormatArray(RequireNumbers(input))}, {RequireTarget(input)}), {caseNumber}, unordered: true);",
            "reverse-string" => $"Check(results, () => Solution.ReverseString({JsonSerializer.Serialize(RequireText(input))}), () => ReferenceReverseString({JsonSerializer.Serialize(RequireText(input))}), {caseNumber});",
            "even-or-odd" => $"Check(results, () => Solution.EvenOrOdd({RequireNumber(input)}), () => ReferenceEvenOrOdd({RequireNumber(input)}), {caseNumber});",
            "find-the-largest" => $"Check(results, () => Solution.FindLargest({FormatArray(RequireNumbers(input))}), () => ReferenceFindLargest({FormatArray(RequireNumbers(input))}), {caseNumber});",
            "count-vowels" => $"Check(results, () => Solution.CountVowels({JsonSerializer.Serialize(RequireText(input))}), () => ReferenceCountVowels({JsonSerializer.Serialize(RequireText(input))}), {caseNumber});",
            "sum-an-array" => $"Check(results, () => Solution.SumArray({FormatArray(RequireNumbers(input))}), () => ReferenceSumArray({FormatArray(RequireNumbers(input))}), {caseNumber});",
            _ => throw new InvalidOperationException("Неизвестный тип задания.")
        };
    }

    private static int[] FindTwoSum(int[] numbers, int target)
    {
        for (var first = 0; first < numbers.Length; first++)
        {
            for (var second = first + 1; second < numbers.Length; second++)
            {
                if (numbers[first] + numbers[second] == target) return [first, second];
            }
        }

        return [];
    }

    private static string FormatArray(int[] numbers) => $"new int[] {{ {string.Join(", ", numbers)} }}";

    private static int[] RequireNumbers(TestCaseInput input) =>
        input.Numbers ?? throw new InvalidOperationException("В проверке отсутствует массив чисел.");

    private static int RequireTarget(TestCaseInput input) =>
        input.Target ?? throw new InvalidOperationException("В проверке отсутствует целевое число.");

    private static int RequireNumber(TestCaseInput input) =>
        input.Number ?? throw new InvalidOperationException("В проверке отсутствует число.");

    private static string RequireText(TestCaseInput input) =>
        input.Text ?? throw new InvalidOperationException("В проверке отсутствует строка.");
}

