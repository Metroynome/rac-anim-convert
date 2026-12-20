using Microsoft.VisualBasic.FileIO;

static class BoneCatalog
{
	public static int search(string category, string? query)
	{
		category = category.ToLowerInvariant();
		if (category != "all" && !Motion.games.Contains(category))
			throw new InvalidDataException("Expected rac1 through rac6 or all.");

		int matches = 0;
		Console.WriteLine("Game\tID\tName\tBones\tStatus\tSource\tOffset");
		foreach (string game in Motion.games)
		{
			if (category != "all" && category != game) continue;
			using var stream = typeof(BoneCatalog).Assembly.GetManifestResourceStream($"catalog.{game}.csv")
				?? throw new InvalidDataException($"Missing catalog for {game}.");
			using var csv = new TextFieldParser(stream);
			csv.SetDelimiters(",");
			csv.ReadFields();
			while (csv.ReadFields() is { } row)
			{
				if (query != null && !row[0].Equals(query, StringComparison.OrdinalIgnoreCase)
					&& !row[1].Contains(query, StringComparison.OrdinalIgnoreCase)) continue;
				Console.WriteLine(game + "\t" + string.Join('\t', row));
				matches++;
			}
		}
		return matches == 0 ? 1 : 0;
	}
}
