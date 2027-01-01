"""
Accepts and rejects all changes in Word files with LibreOffice and writes what is left as text. eng/judge.py runs it with the Python that comes with LibreOffice:

    <LibreOffice>/program/python eng/judge_changes.py <folder for the texts> <name.both.docx>...

For each file it writes name.new.made.txt and name.old.made.txt, and name.new.txt and name.old.txt of the files name.new.docx and name.old.docx beside it.
"""

import sys
from pathlib import Path

import officehelper
from com.sun.star.beans import PropertyValue
from com.sun.star.uno import RuntimeException


def given(**values):
    return tuple(PropertyValue(name, 0, value, 0) for name, value in values.items())


def main():
    out, files = Path(sys.argv[1]), [Path(one) for one in sys.argv[2:]]
    context = officehelper.bootstrap()
    desktop = context.ServiceManager.createInstanceWithContext("com.sun.star.frame.Desktop", context)
    dispatcher = context.ServiceManager.createInstanceWithContext("com.sun.star.frame.DispatchHelper", context)

    def write(file, target, *commands):
        document = desktop.loadComponentFromURL(file.resolve().as_uri(), "_blank", 0, given(Hidden=True))
        for command in commands:
            dispatcher.executeDispatch(document.CurrentController.Frame, command, "", 0, ())
        if commands:
            document.TextFields.refresh()  # a reference keeps the number that it had before, until somebody asks for the new one
        document.storeToURL(target.resolve().as_uri(), given(FilterName="Text (encoded)", FilterOptions="UTF8,LF"))
        document.close(True)

    try:
        for file in files:
            name = file.name.split(".")[0]
            write(file, out / f"{name}.new.made.txt", ".uno:AcceptAllTrackedChanges")
            write(file, out / f"{name}.old.made.txt", ".uno:RejectAllTrackedChanges")
            for kind in ("new", "old"):
                write(file.with_name(f"{name}.{kind}.docx"), out / f"{name}.{kind}.txt")
    finally:
        try:
            desktop.terminate()
        except RuntimeException:
            pass  # it is gone already


if __name__ == "__main__":
    main()
