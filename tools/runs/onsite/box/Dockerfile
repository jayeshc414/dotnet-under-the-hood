# A server with a real systemd, as at the customer's. Only for lab.sh service. Every password in here is made up.
FROM ubuntu:24.04
RUN apt-get update -qq && DEBIAN_FRONTEND=noninteractive apt-get install -y -qq systemd systemd-sysv dbus curl ca-certificates libicu74 locales >/dev/null && locale-gen de_DE.UTF-8 >/dev/null && apt-get clean \
 && rm -f /lib/systemd/system/multi-user.target.wants/* /etc/systemd/system/*.wants/* /lib/systemd/system/local-fs.target.wants/* /lib/systemd/system/sockets.target.wants/*udev* /lib/systemd/system/basic.target.wants/* \
 && useradd -m anna && useradd -r -s /usr/sbin/nologin portal && printf 'export HTTPS_PROXY=http://proxy.corp.example:3128\nexport LANG=de_DE.UTF-8\n' >> /home/anna/.bash_profile \
 && mkdir -p /etc/portal/secrets && printf 'Winter;2009!' > /etc/portal/secrets/sql && printf 'PORTAL_Sql__Password=Winter;2009!\n' > /etc/portal/secrets.env && chmod 700 /etc/portal/secrets && chmod 600 /etc/portal/secrets/sql /etc/portal/secrets.env \
 && cp /usr/bin/whoami /usr/local/bin/whoami-as-root && chmod 4755 /usr/local/bin/whoami-as-root
COPY --chmod=755 try.sh /usr/local/bin/try.sh
STOPSIGNAL SIGRTMIN+3
CMD ["/sbin/init"]
