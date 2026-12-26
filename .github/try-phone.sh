#!/bin/bash
# Starts an emulator, installs the app ($1) and uses it as the PC's speaker. $2 = Android API level. Leaves pictures and logs in ./phone.
set -u
apk=$1 api=$2; app=io.github.ngocanh0202.deskmate; mkdir -p phone; failed=0
export PATH="$ANDROID_HOME/cmdline-tools/latest/bin:$ANDROID_HOME/platform-tools:$ANDROID_HOME/emulator:$PATH"
image="system-images;android-$api;google_apis;x86_64"
export ANDROID_AVD_HOME=$HOME/.android/avd; mkdir -p "$ANDROID_AVD_HOME" # the tools disagree about the default
yes | sdkmanager --install "$image" platform-tools emulator >/dev/null 2>&1
echo no | avdmanager create avd -n phone -k "$image" -d pixel_5 --force >/dev/null
emulator -avd phone -no-window -no-audio -no-boot-anim -no-snapshot -gpu swiftshader_indirect >phone/emulator.txt 2>&1 &
timeout 240 adb wait-for-device shell 'while [ "$(getprop sys.boot_completed)" != 1 ]; do sleep 1; done' || { echo "No emulator"; tail -20 phone/emulator.txt; exit 1; }
adb shell settings put global window_animation_scale 0; adb shell settings put system screen_off_timeout 600000

ok() { echo "OK      $1"; }; bad() { echo "FAILED  $1"; failed=1; }
# Looks until $2 seconds have passed, and at least three times: reading the screen can itself take ten seconds.
check() { local what=$1 limit=$2 from=$SECONDS i=0; shift 2; while :; do if "$@" >/dev/null 2>&1; then ok "$what ($((SECONDS - from))s)"; return; fi; i=$((i + 1)); [ $i -ge 3 ] && [ $((SECONDS - from)) -ge "$limit" ] && break; sleep 1; done; bad "$what"; }
screen() { adb exec-out uiautomator dump /dev/tty 2>/dev/null; }
texts() { screen | grep -oE 'text="[^"]+"' ; }
sees() { screen | grep -qF "$1"; }
tap() { tap_by "text=\"$1\""; }
tap_by() { local b; b=$(screen | tr '>' '\n' | grep -F "$1" | grep -oE '\[[0-9]+,[0-9]+\]\[[0-9]+,[0-9]+\]' | head -1 | tr '][' ',,' | tr -s ,); IFS=, read -r _ a b2 c d _ <<<"$b"; [ -n "${d:-}" ] && adb shell input tap $(((a + c) / 2)) $(((b2 + d) / 2)); }
picture() { adb exec-out screencap -p >"phone/$1.png"; }
pc() { grep -q "$1" phone/pc.txt; }
plays() { adb shell dumpsys audio | grep -E "u/pid:$uid/" | grep -q "state:started"; }
runs() { adb shell dumpsys activity services $app | grep -q "isForeground=true"; }
start_pc() { dotnet "$PC" phone/pcdata "$@" >>phone/pc.txt 2>&1 & pcid=$!; }

adb install -r "$apk" || exit 1
[ "$api" -ge 33 ] && adb shell pm grant $app android.permission.POST_NOTIFICATIONS
uid=$(adb shell pm list packages -U $app | grep -oE 'uid:[0-9]+' | cut -d: -f2); echo "uid $uid"; [ -n "$uid" ] || exit 1
# The ports lead to the emulator's mobile network. Android cuts what runs over it when Wi-Fi is there too, so it must be the only one, and up.
adb shell svc wifi disable; online() { adb shell dumpsys connectivity | grep -E "^ *NetworkAgentInfo" | grep -v WIFI | grep -q "VALIDATED"; }
check "the mobile network is up" 60 online; sleep 3
adb logcat -c
for r in tcp:47800 udp:47801 udp:47802; do adb emu redir add $r:${r#*:}; done
adb shell monkey -p $app -c android.intent.category.LAUNCHER 1 >/dev/null
check "the app shows how to pair" 30 sees "Thêm máy phụ"; picture 1-pair

start_pc refuse; check "the phone says so when the PC refuses" 40 sees "PC đã từ chối"; wait $pcid; rm -rf phone/pcdata; : >phone/pc.txt
start_pc
check "the PC finds the phone" 25 pc FOUND
# An emulator that has only just started can be too slow for the PC's limit of 5 seconds. A user would press the button again.
for i in $(seq 15); do pc CODE && break; sleep 1; done
pc CODE || { echo "NOTE    the first pairing did not begin; trying once more"; kill $pcid 2>/dev/null; start_pc; }
check "a code on the PC" 20 pc CODE
code=$(grep -oE 'CODE .*' phone/pc.txt | cut -c6-); [ -n "$code" ] || exit 1; check "the same code on the phone" 10 sees "$code"; picture 2-code
tap "Khớp"
check "paired" 15 pc PAIRED; check "connected" 15 pc CONNECTED
check "the phone is a speaker, and cannot be controlled" 10 pc "SPEAKERS Loa điện thoại CONTROL False"
check "says that it plays" 15 sees "Đang làm loa cho Test PC"; check "Android plays it" 10 plays
sleep 3; picture 3-playing; texts
adb shell cmd uimode night yes; sleep 3; picture 3-playing-dark; check "goes on in the dark look" 10 sees "Đang làm loa cho Test PC"
tap_by 'content-desc="Cài đặt"'; check "the settings open" 10 sees "Phiên bản"; picture 6-settings-dark
adb shell cmd uimode night no; sleep 3; picture 6-settings; adb shell input keyevent 4; check "and close" 10 sees "Đang làm loa cho Test PC"

adb shell input keyevent 223; adb shell dumpsys battery unplug; adb shell dumpsys deviceidle force-idle | tail -1
sleep 45
if pc LOST; then bad "still connected with the screen off"; else ok "still connected with the screen off"; fi
if plays; then ok "still plays with the screen off"; else bad "still plays with the screen off"; fi
adb shell dumpsys deviceidle unforce >/dev/null; adb shell dumpsys battery reset; adb shell input keyevent 224; adb shell wm dismiss-keyguard; sleep 2

adb emu gsm call 5551234; check "quiet during a call" 10 sees "Đang nhường loa"; picture 4-call
adb emu gsm cancel 5551234; adb shell monkey -p $app -c android.intent.category.LAUNCHER 1 >/dev/null
check "plays again after the call" 15 sees "Đang làm loa cho Test PC"

kill $pcid; adb emu gsm call 5551234; start_pc
check "a call goes on when the PC starts" 30 sees "Đang nhường loa"; sleep 4
adb emu gsm cancel 5551234; adb shell monkey -p $app -c android.intent.category.LAUNCHER 1 >/dev/null
check "and then the PC is heard" 15 sees "Đang làm loa cho Test PC"; check "Android plays it" 5 plays

kill $pcid; check "notices that the PC is gone" 15 sees "Đang chờ Test PC"
start_pc; check "comes back by itself" 40 sees "Đang làm loa cho Test PC"

task=$(adb shell am stack list | grep -B0 "$app" | grep -oE 'taskId=[0-9]+' | head -1 | cut -d= -f2); adb shell am stack remove "$task" >/dev/null 2>&1; sleep 3
if runs && plays; then ok "goes on after the app is swiped away"; else bad "goes on after the app is swiped away"; fi

adb shell am force-stop $app; sleep 1; adb shell monkey -p $app -c android.intent.category.LAUNCHER 1 >/dev/null
check "still paired when started again" 40 sees "Đang làm loa cho Test PC"

adb install -r "$apk" >/dev/null; again() { runs && plays; }
check "plays again after an update, without being opened" 40 again; adb shell monkey -p $app -c android.intent.category.LAUNCHER 1 >/dev/null; sleep 3

before=$(grep -c LOST phone/pc.txt); adb shell cmd statusbar expand-notifications; sleep 2; picture 5-notification
sees "Dừng" || { tap "Deskmate"; sleep 1; }
tap "Dừng"; stopped() { ! runs && [ "$(grep -c LOST phone/pc.txt)" -gt "$before" ]; }
check "the notification stops it" 15 stopped; adb shell cmd statusbar collapse
kill $pcid 2>/dev/null
adb shell monkey -p $app -c android.intent.category.LAUNCHER 1 >/dev/null; check "stays off when it is only looked at again" 10 sees "Đang tắt"; picture 7-off

version() { adb shell dumpsys package $app | grep -m1 versionName | tr -d '\r' | sed 's/.*=//'; }
newest=$(curl -sL https://github.com/ngocanh0202/Deskmate/releases/latest/download/latest.json | grep -oE '"version":"[^"]+"' | cut -d'"' -f4); own=$(version); echo "own $own, newest $newest"
if [ "$own" != "$newest" ] && [ "$(printf '%s\n' "$own" "$newest" | sort -V | tail -1)" = "$newest" ] && [ -n "${KEY:-}" ]; then # another signature cannot be updated
  adb shell am force-stop $app; adb shell monkey -p $app -c android.intent.category.LAUNCHER 1 >/dev/null
  for i in $(seq 8); do sees "Có bản mới $newest" && break; sleep 1; done
  if ! sees "Có bản mới $newest"; then # ask in the settings, which say what is wrong
    tap_by 'content-desc="Cài đặt"'; sleep 2; tap "Nhấn để kiểm tra bản mới."; sleep 6; texts; picture 8-why
    sees "GitHub đang giới hạn" && limited=1; adb shell input keyevent 4; sleep 1
  fi
fi
if [ "${limited:-0}" = 1 ]; then echo "SKIPPED the update: GitHub answers no more questions from this runner's network, and the app said so"
elif [ "$own" != "$newest" ] && [ "$(printf '%s\n' "$own" "$newest" | sort -V | tail -1)" = "$newest" ] && [ -n "${KEY:-}" ]; then
  check "offers the new version" 25 sees "Có bản mới $newest"; picture 8-update
  tap "Cập nhật"; asks() { adb shell dumpsys activity activities | grep -E "mResumedActivity|topResumedActivity|ResumedActivity" | grep -qi packageinstaller; }
  sleep 1; picture 8-update-loading
  check "Android asks whether this app may install" 60 asks; sleep 2; picture 9-asks
  adb shell input keyevent 4; sleep 2; offers() { sees 'text="Cập nhật"' || sees 'text="Cài đặt"'; }
  check "after a no it is still offered" 15 offers; picture 9-after-no
  adb shell appops set $app REQUEST_INSTALL_PACKAGES allow; sleep 2; adb shell monkey -p $app -c android.intent.category.LAUNCHER 1 >/dev/null
  check "it can be tried again" 25 offers; tap "Cập nhật" || tap "Cài đặt"
  check "Android asks whether to update" 60 asks; sleep 2; picture 10-install; texts
  for b in Update UPDATE Install INSTALL; do tap "$b" && break; done
  updated() { [ "$(version)" = "$newest" ]; }; check "updated to $newest" 60 updated
else echo "SKIPPED the update: $own is not older than $newest, or not signed with our key"; fi

adb logcat -d >phone/logcat.txt
if grep -E "Process: $app|ANR in $app|Unhandled|Fatal signal.*$app" phone/logcat.txt; then grep -A12 "FATAL EXCEPTION" phone/logcat.txt | head -40; bad "no crash"; else ok "no crash"; fi
echo "--- PC"; cat phone/pc.txt; echo "--- log"; grep -E " Deskmate|DOTNET|mono-rt" phone/logcat.txt | tail -20
adb emu kill >/dev/null 2>&1
exit $failed
