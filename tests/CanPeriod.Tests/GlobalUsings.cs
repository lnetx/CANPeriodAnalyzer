global using Xunit;

// WPF 工程的隐式 using 集合不含 System.IO（WindowsDesktop SDK 的默认集合更小），
// 而测试里大量使用 Path / File / Directory，这里显式补上。
global using System.IO;
