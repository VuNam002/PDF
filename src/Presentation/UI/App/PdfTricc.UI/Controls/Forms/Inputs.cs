namespace PdfTricc.UI.Controls;

public class Input : Entry
{
}

public class BareEntry : Entry
{
    public BareEntry()
    {
        BackgroundColor = Colors.Transparent;
    }
}

public class Textarea : Editor
{
    public Textarea()
    {
        AutoSize = EditorAutoSizeOption.TextChanges;
        MinimumHeightRequest = 80;
    }
}

/// <summary>Ô nhập nhiều dòng không viền, không nền — để đặt trong một khung tự vẽ.</summary>
public class BareTextarea : Editor
{
    public BareTextarea()
    {
        AutoSize = EditorAutoSizeOption.TextChanges;
    }
}

public class Select : Picker
{
}

public class ScrollArea : ScrollView
{
}
