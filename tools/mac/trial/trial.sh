#!/bin/bash
# A trial, not part of Ignis: which way of keeping the key makes a Mac ask again after an update. Runs on GitHub's Mac.
set -uo pipefail
cd "$(mktemp -d)"; here=$OLDPWD
sw_vers; security default-keychain; security login-keychain
limit() { perl -e 'alarm shift; exec @ARGV' "$@"; }
for v in 1 2 3; do clang -DV="\"$v\"" -framework Security -framework CoreFoundation "$here/tools/mac/trial/kc.c" -o kc$v || exit 1; done
echo "=== a certificate of our own"
cat > c.cnf <<'C'
[req]
distinguished_name=dn
x509_extensions=x
prompt=no
[dn]
CN=Ignis trial signing
[x]
basicConstraints=critical,CA:false
keyUsage=critical,digitalSignature
extendedKeyUsage=critical,codeSigning
C
/usr/bin/openssl req -x509 -newkey rsa:2048 -nodes -keyout k.pem -out c.pem -days 3650 -config c.cnf 2> /dev/null
/usr/bin/openssl pkcs12 -export -inkey k.pem -in c.pem -out c.p12 -passout pass:trial
security create-keychain -p trial sign.keychain
security import c.p12 -k sign.keychain -P trial -T /usr/bin/codesign
security set-key-partition-list -S apple-tool:,apple:,codesign: -s -k trial sign.keychain > /dev/null
security list-keychains -d user -s "$HOME/Library/Keychains/login.keychain-db" sign.keychain
for way in adhoc ours; do
  mkdir $way
  for v in 1 2 3; do
    cp kc$v $way/kc$v
    if [ $way = adhoc ]; then codesign -f -s - -i co.za.webignite.trial -o runtime $way/kc$v
    else limit 30 codesign -f -s "Ignis trial signing" -i co.za.webignite.trial -o runtime $way/kc$v; fi
  done
  echo "--- $way: what the Mac knows each version by"
  for v in 1 2; do codesign -d -r- $way/kc$v 2>&1 | grep designated; done
done
# An update puts the new program in the old one's place, so each version runs from the same path.
mkdir app
for way in adhoc ours; do
  echo "=== signed $way"
  cp -f $way/kc1 app/kc; limit 20 app/kc add $way-plain; limit 20 app/kc addopen $way-open; limit 20 app/kc read $way-plain
  for v in 2 3; do
    rm app/kc; cp $way/kc$v app/kc
    limit 20 app/kc read $way-plain; limit 20 app/kc read $way-open
  done
done
echo "=== through the Mac's own security program"
printf 'add-generic-password -s "Ignis trial" -a tool -w c2VjcmV0\n' | limit 20 /usr/bin/security -i; echo "add: $?"
for v in 1 2 3; do s=$(perl -MTime::HiRes=time -e 'print time'); got=$(limit 20 /usr/bin/security find-generic-password -s "Ignis trial" -a tool -w 2>&1); echo "read $v: $? '$got' $(perl -MTime::HiRes=time -e "printf '%.2f s', time-$s")"; done
echo "a program that isn't the tool reads that one:"; limit 20 app/kc read tool
echo "twice: $(printf 'add-generic-password -s "Ignis trial" -a tool -w b3RoZXI=\n' | limit 20 /usr/bin/security -i 2>&1) $?"
echo "missing: $(limit 20 /usr/bin/security find-generic-password -s "Ignis trial" -a nothere -w 2>&1) $?"
echo "40 at once:"; for i in $(seq 40); do (limit 30 /usr/bin/security find-generic-password -s "Ignis trial" -a tool -w 2>&1) & done | sort | uniq -c; wait
echo "the tool reads one a program made:"; limit 15 /usr/bin/security find-generic-password -s "Ignis trial" -a adhoc-open -w 2>&1; echo "open: $?"
limit 15 /usr/bin/security find-generic-password -s "Ignis trial" -a adhoc-plain -w 2>&1; echo "plain: $?"
echo "=== who each entry lets in"
limit 40 security dump-keychain -a "$HOME/Library/Keychains/login.keychain-db" 2>&1 | grep -A45 'Ignis trial' | grep -E 'acct|svce|authorizations|applications|description|requirement|null|any|partition|cdhash|[0-9]: ' | head -150
exit 0
