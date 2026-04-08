using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace EmptyFolderRemover
{
    class Program
    {
        // P/Invoke для перемещения в корзину (SHFileOperation)
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct SHFILEOPSTRUCT
        {
            public IntPtr hwnd;
            public uint wFunc;
            public string pFrom;
            public string pTo;
            public ushort fFlags;
            [MarshalAs(UnmanagedType.Bool)]
            public bool fAnyOperationsAborted;
            public IntPtr hNameMappings;
            public string lpszProgressTitle;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHFileOperation(ref SHFILEOPSTRUCT lpFileOp);

        private const uint FO_DELETE = 0x0003;
        private const ushort FOF_ALLOWUNDO = 0x0040;   // в корзину
        private const ushort FOF_NOCONFIRMATION = 0x0010;
        private const ushort FOF_SILENT = 0x0004;

        private static int deletedFolders = 0;
        private static readonly object consoleLock = new object();

        static void Main(string[] args)
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;

            // Работаем только в папке, где находится приложение
            string targetDir = AppDomain.CurrentDomain.BaseDirectory;
            Console.WriteLine($"Приложение работает в папке: {targetDir}");
            Console.WriteLine("Будут удалены ВСЕ пустые папки (включая вложенные) в этой папке.");
            Console.Write("Продолжить? (Y/N): ");
            if (Console.ReadKey().Key != ConsoleKey.Y)
            {
                Console.WriteLine("\nОперация отменена.");
                return;
            }
            Console.WriteLine();

            try
            {
                // 1. Собираем все подпапки (исключая целевую) с их глубиной
                Console.WriteLine("Сбор информации о папках...");
                var folders = GetAllSubfoldersWithDepth(targetDir);
                int total = folders.Count;
                if (total == 0)
                {
                    Console.WriteLine("Нет папок для обработки.");
                    return;
                }
                Console.WriteLine($"Найдено папок для проверки: {total}");

                // 2. Сортируем по убыванию глубины (самые глубокие первыми)
                var sorted = folders.OrderByDescending(f => f.Depth).ToList();

                // 3. Удаляем пустые папки
                Console.WriteLine("Начинаю удаление пустых папок...");
                int processed = 0;
                foreach (var folder in sorted)
                {
                    bool isDeleted = TryDeleteEmptyFolder(folder.Path);
                    if (isDeleted) deletedFolders++;

                    processed++;
                    lock (consoleLock)
                    {
                        int percent = (int)((double)processed / total * 100);
                        Console.Write($"\rПрогресс: {percent}% ({processed}/{total}) | Удалено: {deletedFolders}");
                    }
                }

                Console.WriteLine($"\n\nГотово. Удалено пустых папок: {deletedFolders}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"\nКритическая ошибка: {ex.Message}");
            }

            Console.WriteLine("\nНажмите любую клавишу для выхода...");
            Console.ReadKey();
        }

        /// <summary>Возвращает список всех подпапок (полный путь + глубина вложенности).</summary>
        private static List<(string Path, int Depth)> GetAllSubfoldersWithDepth(string rootDir)
        {
            var result = new List<(string, int)>();
            var stack = new Stack<(string Path, int Depth)>();
            stack.Push((rootDir, 0));

            while (stack.Count > 0)
            {
                var (current, depth) = stack.Pop();
                try
                {
                    foreach (string subDir in Directory.EnumerateDirectories(current))
                    {
                        result.Add((subDir, depth + 1));
                        stack.Push((subDir, depth + 1));
                    }
                }
                catch (UnauthorizedAccessException)
                {
                    Console.WriteLine($"Нет доступа к папке, пропускаем: {current}");
                }
                catch (PathTooLongException)
                {
                    Console.WriteLine($"Слишком длинный путь, пропускаем: {current}");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Ошибка при обходе {current}: {ex.Message}");
                }
            }
            return result;
        }

        /// <summary>Проверяет, пуста ли папка, и если да – перемещает её в корзину.</summary>
        private static bool TryDeleteEmptyFolder(string folderPath)
        {
            try
            {
                // Пустая = нет ни файлов, ни подпапок (включая скрытые/системные)
                bool isEmpty = !Directory.EnumerateFileSystemEntries(folderPath).Any();
                if (!isEmpty) return false;

                // Перемещение в корзину через SHFileOperation
                return MoveToRecycleBin(folderPath);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"\nОшибка при проверке/удалении {folderPath}: {ex.Message}");
                return false;
            }
        }

        /// <summary>Перемещает указанную папку в корзину. Возвращает true при успехе.</summary>
        private static bool MoveToRecycleBin(string path)
        {
            // SHFileOperation требует двойной завершающий нуль
            string from = path + "\0\0";
            SHFILEOPSTRUCT shf = new SHFILEOPSTRUCT
            {
                wFunc = FO_DELETE,
                pFrom = from,
                fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT,
                hwnd = IntPtr.Zero
            };

            int result = SHFileOperation(ref shf);
            return result == 0; // 0 = успех
        }
    }
}