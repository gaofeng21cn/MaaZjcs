from datetime import datetime
from pathlib import Path
import tkinter as tk
from tkinter import messagebox, ttk


def main():
    path = Path(__file__).resolve().parents[1] / 'config/scheduled-catchup.txt'
    window = tk.Tk()
    window.title('MaaZjcs · 定时补跑设置')
    window.resizable(False, False)
    panel = ttk.Frame(window, padding=20)
    panel.pack(fill='both', expand=True)
    enabled = tk.BooleanVar(value=path.is_file())
    ttk.Checkbutton(panel, text='错过定时后补跑', variable=enabled).pack(anchor='w')
    ttk.Label(panel, wraplength=380, justify='left', text=(
        '开启后，当天错过的启动任务会在 MFA 空闲时按时间补跑。'
        '多配置时，请先在 MFA「定时设置」启用自定义配置，并为每个定时选择配置。'
        '通过「启动杖剑自动化.cmd」打开 MFA 后生效。'
    )).pack(anchor='w', pady=(10, 16))

    def save():
        try:
            if enabled.get() and not path.exists():
                path.parent.mkdir(parents=True, exist_ok=True)
                temporary = path.with_suffix('.new')
                temporary.write_text(datetime.now().strftime('%Y-%m-%d %H:%M:%S'), encoding='ascii')
                temporary.replace(path)
            elif not enabled.get():
                path.unlink(missing_ok=True)
        except OSError as error:
            messagebox.showerror('保存失败', str(error), parent=window)
            return
        window.destroy()

    ttk.Button(panel, text='保存', command=save).pack(anchor='e')
    window.mainloop()


if __name__ == '__main__':
    main()
