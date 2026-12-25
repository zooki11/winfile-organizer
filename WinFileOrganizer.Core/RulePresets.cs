namespace WinFileOrganizer.Core;
public static class RulePresets
{
    public static IReadOnlyList<SortRule> Create() =>
    [
        new() { Name="Счета и акты", Extensions=["pdf","docx","xlsx"], NameMatchMode=NameMatchMode.Regex,
            NamePattern=@"(?<!\p{L})(?:сч[её]т|акт|invoice)(?!\p{L})", DestinationDirectory=@"Sorted\Счета", PathTemplate="{yyyy}-{MM}/{name}" },
        new() { Name="Документы", Extensions=["txt","md","csv","json","doc","docx","pdf","xlsx","pptx"], DestinationDirectory=@"Sorted\Документы" },
        new() { Name="Архивы", Extensions=["zip","rar","7z","gz","tar"], DestinationDirectory=@"Sorted\Архивы" },
        new() { Name="Изображения", Extensions=["png","jpg","jpeg","webp","gif","svg","bmp","heic"], DestinationDirectory=@"Sorted\Изображения" }
    ];
}
