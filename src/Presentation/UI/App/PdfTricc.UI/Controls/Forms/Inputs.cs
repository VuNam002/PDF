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

public class Select : Picker
{
}

public class ScrollArea : ScrollView
{
}
