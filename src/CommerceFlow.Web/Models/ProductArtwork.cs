namespace CommerceFlow.Web.Models;
public static class ProductArtwork
{
    public static string Path(string slug,string? key=null)
    {
        var asset=key is "product" or "keyboard" or "hub" or "headphones" ? key : slug switch {
            "compact-mechanical-keyboard"=>"keyboard",
            "usb-c-desk-hub"=>"hub",
            "studio-wireless-headphones"=>"headphones",
            _=>"product"
        };
        return "/images/products/"+asset+".svg";
    }
}

