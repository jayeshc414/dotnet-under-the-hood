# What's in a dump that nobody wanted to give away? inside.py file name=text ... counts texts as .NET keeps them (UTF-16) and as the system does (UTF-8).
import sys
data = open(sys.argv[1], 'rb').read()
print('   in it: ' + ', '.join(f"{name} x{data.count(t.encode()) + data.count(t.encode('utf-16-le')):,}" for name, t in (a.split('=', 1) for a in sys.argv[2:])))
