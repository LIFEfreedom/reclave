"""The emulator stand the golden scripts of this folder run on; import it before gcemu.

The stand (gcemu.py and the original GameClasses.dll) lives in analysis/work/, which the repository
does not carry: it works on the files of the game. What it does is told in analysis/gameplay/ai.md,
"Стенд эмуляции". The vectors the scripts made are in tests/Reclave.Engine.Tests/Fixtures/ and need
no stand.
"""
import sys
from pathlib import Path

STAND = Path('analysis/work/ai')

if not (STAND / 'gcemu.py').is_file():
    sys.exit(f'{Path(sys.argv[0]).name}: no emulator stand at {STAND.resolve()}. It is local and not in the '
             'repository (see analysis/tools/stand.py); run the script from the repository root.')

sys.path.insert(0, str(STAND))
