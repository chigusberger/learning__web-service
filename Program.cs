using System.Diagnostics;
using System.Text.Json;

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();
app.UseDefaultFiles();
app.UseStaticFiles();

app.MapPost("/api/run", async (RunRequest request, IWebHostEnvironment env, CancellationToken cancellationToken) =>
{
    var task = Tasks.All.FirstOrDefault(x => x.Id == request.TaskId);
    if (task is null || string.IsNullOrWhiteSpace(request.Code) || request.Code.Length > 20_000)
        return Results.BadRequest(new { error = "Проверьте выбранное задание и код решения." });

    var folder = Path.Combine(Path.GetTempPath(), "codepad-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(folder);
    try
    {
        await File.WriteAllTextAsync(Path.Combine(folder, "Runner.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net11.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable></PropertyGroup></Project>", cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(folder, "Program.cs"), task.Harness(request.Code), cancellationToken);
        var start = new ProcessStartInfo("dotnet", "run --project Runner.csproj --verbosity quiet")
        {
            WorkingDirectory = folder,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        start.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        using var process = Process.Start(start);
        if (process is null) return Results.Problem("Не удалось запустить среду C#.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            try { process.Kill(true); } catch { }
            return Results.Ok(new RunResponse([], "Время выполнения истекло. Проверьте, не зациклился ли код."));
        }
        var stdout = await process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderr = await process.StandardError.ReadToEndAsync(cancellationToken);
        var resultLine = stdout.Split('\n').LastOrDefault(line => line.StartsWith("RESULT:", StringComparison.Ordinal));
        if (resultLine is not null)
        {
            var cases = JsonSerializer.Deserialize<List<TestResult>>(resultLine[7..]);
            return Results.Ok(new RunResponse(cases ?? [], null));
        }
        var runtimeError = stdout.Split('\n').LastOrDefault(line => line.StartsWith("ERROR:", StringComparison.Ordinal));
        var error = runtimeError?[6..].Trim() ?? stderr.Split("error ", StringSplitOptions.RemoveEmptyEntries).LastOrDefault()?.Trim();
        return Results.Ok(new RunResponse([], string.IsNullOrWhiteSpace(error) ? "Не удалось запустить решение." : error[..Math.Min(error.Length, 500)]));
    }
    finally
    {
        try { Directory.Delete(folder, true); } catch { }
    }
});

app.MapGet("/api/tasks", () => Tasks.All.Select(t => new { t.Id, t.Title, t.Summary, t.Topic, t.Description, t.Note, t.Example, t.Explanation, t.Starter, t.Order }));
app.Run();

record RunRequest(string TaskId, string Code);
record TestResult(bool Ok, string Label, string Detail);
record RunResponse(List<TestResult> Cases, string? Error);

sealed record Exercise(string Id, string Title, string Summary, string Topic, string Description, string Note, string Example, string Output, string Explanation, string Starter, int Order, Func<string, string> Harness);

static class Tasks
{
    private static string Build(string code, string calls) => "using System.Text.Json;\npublic static class Solution {\n" + code + "\n}\nclass Runner { static void Main() { try { var cases = new List<object>(); " + calls + " Console.WriteLine(\"RESULT:\" + JsonSerializer.Serialize(cases)); } catch (Exception e) { Console.WriteLine(\"ERROR:\" + e.Message); } } static void Check<T>(List<object> cases, T actual, T expected, int n, bool unordered = false) { if (unordered && actual is int[] a && expected is int[] b) { Array.Sort(a); Array.Sort(b); } var ok = JsonSerializer.Serialize(actual) == JsonSerializer.Serialize(expected); cases.Add(new { ok, label = \"Проверка \" + n, detail = ok ? \"Пройдено\" : \"Ожидалось \" + JsonSerializer.Serialize(expected) + \", получено \" + JsonSerializer.Serialize(actual) + \".\" }); } }";

    public static readonly Exercise[] All =
    [
        new("two-sum", "Two Sum", "Найдите два числа, сумма которых равна цели.", "Массивы", "Дан массив целых чисел nums и число target. Верните индексы двух значений, сумма которых равна target.", "Решение ровно одно; нельзя использовать один элемент дважды. Порядок индексов не важен.", "nums = [2, 7, 11, 15], target = 9", "[0, 1]", "nums[0] + nums[1] равно 9, поэтому ответ — [0, 1].", "// Найдите индексы двух чисел с заданной суммой.\npublic static int[] TwoSum(int[] nums, int target)\n{\n    // Напишите решение\n    return [];\n}", 1, code => Build(code, "Check(cases, Solution.TwoSum([2,7,11,15],9), new[]{0,1},1,true); Check(cases, Solution.TwoSum([3,2,4],6), new[]{1,2},2,true); Check(cases, Solution.TwoSum([3,3],6), new[]{0,1},3,true);")),
        new("reverse-string", "Reverse a String", "Прочитайте строку справа налево.", "Строки", "Получив строку text, верните новую строку с символами в обратном порядке.", "Пробелы и знаки препинания — тоже символы. Пустая строка остаётся пустой.", "text = \"hello\"", "\"olleh\"", "Символы слова hello в обратном порядке образуют olleh.", "// Переверните строку.\npublic static string ReverseString(string text)\n{\n    // Напишите решение\n    return \"\";\n}", 2, code => Build(code, "Check(cases, Solution.ReverseString(\"hello\"), \"olleh\",1); Check(cases, Solution.ReverseString(\"a b!\"), \"!b a\",2); Check(cases, Solution.ReverseString(\"\"), \"\",3);")),
        new("even-or-odd", "Even or Odd", "Определите, чётное число или нечётное.", "Числа", "Для целого number верните строку «Even», если число делится на два без остатка, иначе «Odd».", "Ноль — чётное число. Отрицательные числа тоже могут быть чётными или нечётными.", "number = 7", "\"Odd\"", "7 делится с остатком, поэтому ответ — Odd.", "// Верните Even или Odd.\npublic static string EvenOrOdd(int number)\n{\n    // Напишите решение\n    return \"\";\n}", 3, code => Build(code, "Check(cases, Solution.EvenOrOdd(7), \"Odd\",1); Check(cases, Solution.EvenOrOdd(0), \"Even\",2); Check(cases, Solution.EvenOrOdd(-4), \"Even\",3);")),
        new("find-the-largest", "Find the Largest", "Найдите самое большое число в массиве.", "Массивы", "Для непустого массива nums верните его наибольшее число.", "В массиве могут быть отрицательные числа и повторяющиеся значения.", "nums = [3, 9, 2, 7]", "9", "9 больше всех остальных значений.", "// Найдите максимум массива.\npublic static int FindLargest(int[] nums)\n{\n    // Напишите решение\n    return 0;\n}", 4, code => Build(code, "Check(cases, Solution.FindLargest([3,9,2,7]), 9,1); Check(cases, Solution.FindLargest([-8,-3,-20]), -3,2); Check(cases, Solution.FindLargest([4]), 4,3);")),
        new("count-vowels", "Count Vowels", "Посчитайте гласные в строке.", "Строки", "Для строки text верните число букв a, e, i, o и u в ней.", "Учитывайте строчные и заглавные латинские гласные.", "text = \"Hello\"", "2", "В Hello две гласные: e и o.", "// Посчитайте гласные a, e, i, o, u.\npublic static int CountVowels(string text)\n{\n    // Напишите решение\n    return 0;\n}", 5, code => Build(code, "Check(cases, Solution.CountVowels(\"Hello\"), 2,1); Check(cases, Solution.CountVowels(\"AEIOU\"), 5,2); Check(cases, Solution.CountVowels(\"rhythm\"), 0,3);")),
        new("sum-an-array", "Sum an Array", "Сложите все числа массива.", "Массивы", "Для массива nums верните сумму всех значений.", "Для пустого массива верните 0.", "nums = [1, 2, 3]", "6", "1 + 2 + 3 равно 6.", "// Сложите значения массива.\npublic static int SumArray(int[] nums)\n{\n    // Напишите решение\n    return 0;\n}", 6, code => Build(code, "Check(cases, Solution.SumArray([1,2,3]), 6,1); Check(cases, Solution.SumArray([]), 0,2); Check(cases, Solution.SumArray([-2,3,-1]), 0,3);"))
    ];
}
