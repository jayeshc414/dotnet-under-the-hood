#!/bin/sh
# what could somebody do who has got into the program?
t() { if sh -c "$2" >/dev/null 2>&1; then echo "  yes  $1"; else echo "  no   $1"; fi; }
echo "as $(whoami):"
t "change the program itself"         "touch /opt/portal/onsite"
t "read what's in Anna's folder"      "cat /home/anna/.bash_profile"
t "read a file of others in /tmp"     "cat /tmp/invoice.csv"
t "become root through a program"     "[ \"\$(/usr/local/bin/whoami-as-root)\" = root ]"
t "write into /etc"                   "touch /etc/try-$$"
t "write into /var/lib/portal"        "touch /var/lib/portal/try-$$"
