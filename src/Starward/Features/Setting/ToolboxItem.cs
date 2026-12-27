using CommunityToolkit.Mvvm.ComponentModel;


namespace Starward.Features.Setting;

public class ToolboxItem : ObservableObject
{


    /// <summary>图标字形。统一用线条样式的，不要混用实心图标或彩色图片。</summary>
    public string Icon { get; set; }


    public string Name { get; set => SetProperty(ref field, value); }


    public string Description { get; set => SetProperty(ref field, value); }


    public string Tag { get; set; }


    public string NameResourceKey { get; set; }


    public string DescriptionResourceKey { get; set; }



    public void UpdateLanguage()
    {
        Name = Lang.ResourceManager.GetString(NameResourceKey) ?? Name;
        Description = Lang.ResourceManager.GetString(DescriptionResourceKey) ?? Description;
    }



    public ToolboxItem(string icon, string tag, string nameResourceKey, string descriptionResourceKey)
    {
        Icon = icon;
        Tag = tag;
        NameResourceKey = nameResourceKey;
        DescriptionResourceKey = descriptionResourceKey;
        UpdateLanguage();
    }



}