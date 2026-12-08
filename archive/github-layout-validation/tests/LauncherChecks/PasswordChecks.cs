using System;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LatteLauncher;
public static class PasswordChecks{
 public static void Run(){Exception? error=null;var thread=new Thread(()=>{try{var entry=new PasswordEntry(20,Brushes.Black);var masked=(PasswordBox)entry.Children[0];var clear=(TextBox)entry.Children[1];masked.Password="synthetic-test-password";
 if(entry.IsRevealed||clear.Visibility!=Visibility.Collapsed||entry.Value!="synthetic-test-password")throw new Exception("Password not hidden by default");
 entry.Reveal(true);if(!entry.IsRevealed||clear.Text!="synthetic-test-password"||masked.Visibility!=Visibility.Collapsed)throw new Exception("Reveal failed");
 clear.Text="changed-test-password";entry.Reveal(false);if(entry.IsRevealed||entry.Value!="changed-test-password"||clear.Text!=""||clear.Visibility!=Visibility.Collapsed)throw new Exception("Hide did not preserve masked password and clear plaintext control");
 var next=new PasswordEntry(20,Brushes.Black);if(next.IsRevealed)throw new Exception("Reveal state leaked across password controls");
 Console.WriteLine("PASS passwords hidden by default, explicit reveal/hide preserves value, hidden plaintext cleared, independent visibility state");
 }catch(Exception e){error=e;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(error!=null)throw error;}
}
