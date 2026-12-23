// 影子之名 — 第二版・360 度伺服專用（Arduino Mega 2560）
// 回饋重點：充氣束縛＋掙脫。沒有震動、沒有風扇。氣囊掙脫後保持鼓著，e 或 z 才放氣。
// 充氣需要氣壓感測器（A0）和斷電會打開的洩氣電磁閥（腳位 9）；AIR_READY 是 true 時照壓力打氣。
// 目前是「計時打氣實驗」（AIR_TIMED）：沒有感測器，每次最多打 3 秒、每輪最多 10 秒，到了就停。
// 不知道壓力、也不會自己放氣：氣囊只能空著放桌上，不能綁在人身上；玩完要手動拔管放氣，再輸入 z 歸零。
// 電源：伺服吃 6V 變壓器，氣泵吃 12V 變壓器，Arduino／陀螺儀吃 USB。
// 吹氣改由 VR 頭盔的麥克風在 Unity 裡偵測，Arduino 不接麥克風。
// 只需要 Arduino IDE 內建的 Servo 和 Wire。
//
// ===== Unity（或序列埠視窗）傳來的單一字母 =====
//   j 猛拉一下（序幕）        t 慢慢收緊（第一幕）
//   l 直接收緊並停住          r 拉力放鬆
//   b 束縛開始：伺服在背景慢慢收緊（WIND_MS，5 秒收到全緊後停住拉著），開始偵測掙脫（試煉三）
//     甩手累積到 SHAKE_NEEDED 次就掙脫，但至少收緊 BIND_MIN（5 秒）才放開；甩手不會讓繩子變鬆
//     束縛期間氣泵一直打氣，直到放開（掙脫、逾時、x）或這位玩家的充氣總量用完（K 校準值；沒校準時 10 秒）
//     掙脫（ESCAPE）後 AIR_COOLDOWN_MS（5 秒）內不打氣（逾時、x 不算）
//   a 第三關持續充氣：Unity 在 Level003 每 0.5 秒送一次，收到就一直打氣（不算額度），只有掙脫後停 5 秒；
//     AIR_HOLD_GAP_MS（1.5 秒）沒收到就停。o、e、f、z 會停掉，Unity 停送一陣子再開始送（例如重新進 Level003）才恢復
//   p 打氣一次（PUMP_MS 那麼久，每位玩家累積最多 35 秒）
//   o 立刻停止打氣
//   n 換關充氣：打 TRANSIT_PUMP_MS（10 秒）。額度跟束縛分開算，每位玩家累積最多 TRANSIT_TOTAL_MAX（30 秒＝三關各一次），z 歸零
//   q 整套測試：氣泵連續打 35 秒，同時伺服連續收線轉 5 秒、再放線轉 5 秒，做兩輪（中途輸入 e、o 立刻中止並把線放回來；s 只停在原地）
//   x 結束束縛：伺服放鬆，氣泵停止（氣囊不放氣）
//   z 換下一位玩家：打開洩氣閥，等氣壓真的降下來才把充氣總量歸零（完成時回報 EVENT:AIREMPTY）
//   f 立刻放氣（伺服不動）
//   s 伺服立刻停轉，並把目前位置當成「全鬆」（伺服停不下來或位置跑掉時用）
//   c 校準打氣：要一直收到 c 才會繼續打（Unity 按住期間每 0.1 秒送一次），0.3 秒沒收到就停；
//     停下來時回報 EVENT:CAL=累積毫秒。可以分好幾次按，沒有時間上限（由按的人控制）；z 歸零
//
// ===== 充氣校準（沒有壓力感測器時，讓人來判斷鬆緊）=====
//   1. 氣囊放乾淨、輸入 z   2. 戴好，按住 c 打氣，剛好就放開   3. K4200 存成這位玩家的充氣時間
//   4. 拔管放氣、輸入 z 之後才開始玩。K 設定之後束縛（b）期間一直打氣，這位玩家累積不超過 K 毫秒
//      （沒放氣、沒輸入 z 時，校準打的氣已經算進總量，b 不會再打）。K0 回到沒校準（束縛時累積最多 10 秒；p 每次最多 3 秒）
//
// ===== 調整模式（大寫字母＋數字，直接在序列埠輸入，不用重新上傳）=====
//   ?  印出目前所有數字      A91 左停止值      B89 右停止值      V40 轉速
//   W5000 拉多長（毫秒）     [  左手方向對調    ]  右手方向對調
//   P10000 每次充氣（毫秒，最多 35000）   T10 伺服拉住幾秒（最少 10）          G120 甩手門檻 1.2g      N15 甩幾次算掙脫
//   重開機後會回到程式裡寫的數字，調好後要把 ? 印出來的數字抄回程式最上面
//   H30 充氣目標 3.0 kPa（不能超過 PRESS_MAX - 1）
//   K4200 這位玩家的充氣時間（毫秒，校準得到的；0＝沒校準）
//   e 全部解除：氣泵停、放氣、伺服放鬆
//
// ===== Arduino 回報給 Unity =====
//   每 0.1 秒一行：SL:0.05,SR:0.12,BIND:0,STRUGGLE:0,PUMP:0
//   STRUGGLE 是掙脫進度 0–100（%），PUMP 是氣泵正在打氣（1）
//   AIR_READY 是 true 時，行尾多一欄 KPA:2.35
//   事件：EVENT:READY / EVENT:ESCAPE / EVENT:TIMEOUT / EVENT:AIRFULL（累積時間用完）
//         EVENT:CAL=4200 校準打氣停了，累積打了幾毫秒
//   氣壓：EVENT:AIRLOCK 打氣關閉或鎖住 / AIRWAIT 還在歸零或放氣 / AIROK 到目標壓力 / AIREMPTY 放完了
//         EVENT:AIROVER 壓力過高 / AIRSENSOR 感測器異常 / AIRLEAK 打很久壓力沒上升（這三種會停泵、放氣、鎖住，輸入 z 才解除）

#include <Wire.h>
#include <Servo.h>
#include <avr/wdt.h>

// ---------- 腳位 ----------
const int IMU_L = 0x68, IMU_R = 0x69;   // 左手 AD0 接 GND，右手 AD0 接 VCC
const int SERVO_L_PIN = 12, SERVO_R_PIN = 13;
const int PUMP = 10;                    // 氣泵 MOS 的訊號

const int VENT = 9;                     // 洩氣電磁閥 MOS 的訊號：HIGH 通電＝關閉，LOW 斷電＝打開放氣（一定要買「常開」型）
const int PRESSURE_PIN = A0;            // 氣壓感測器 MPX5050GP；A0 和 GND 之間加一顆 100k 電阻，線掉了才會讀到 0

// ---------- 氣壓保護 ----------
const bool AIR_READY = false;           // 感測器和洩氣閥都裝好、測過之後才改成 true。false 時不看壓力
const bool AIR_TIMED = true;            // 計時打氣實驗：AIR_READY 是 false 時也能打氣，只靠時間停。改成 false 就完全不打氣
const unsigned long TIMED_MS_MAX = 3000;      // 計時打氣：單次上限 3 秒（P 指令和整套測試 q 也不能超過）
const unsigned long TIMED_TOTAL_MAX = 10000;  // 計時打氣：每輪累積上限 10 秒，輸入 z 才歸零
const unsigned long CAL_KEEPALIVE_MS = 300;   // 校準打氣：這麼久沒收到 c 就停（Unity 當掉、USB 被拔掉也會停）
const float PRESS_MAX = 5.0;            // 上限（kPa），超過就停泵放氣；故意不能用指令改
float PRESS_TARGET = 3.0;               // 打到這個壓力就停（kPa，3 kPa 約 22 mmHg），用 H 指令調整
const float PRESS_EMPTY = 0.5;          // 低於這個算放完了
const unsigned long LEAK_MS = 20000;    // 累積打了這麼久壓力還沒到 PRESS_EMPTY，就當作漏氣或管子掉了
const bool VENT_ON_RELEASE = false;     // true＝掙脫、逾時、x 時也放氣
const unsigned long AIR_COOLDOWN_MS = 5000;   // 束縛結束（掙脫、逾時、x）後這麼久不充氣
const unsigned long TRANSIT_PUMP_MS = 10000;  // 換關充氣（n）每次打幾毫秒
const unsigned long TRANSIT_TOTAL_MAX = 30000; // 換關充氣另外算的額度：每位玩家累積最多這麼久（三關各 10 秒），z 歸零
const unsigned long AIR_HOLD_GAP_MS = 1500;   // 第三關持續充氣：這麼久沒收到 a 就停（離開第三關、Unity 當掉、USB 拔掉）

// ---------- 依實際手感調整 ----------
// ---- 360 度連續旋轉伺服：只能控制「往哪轉、轉多快」，用「轉幾毫秒」來估算捲了多少線 ----
int L_STOP = 90, R_STOP = 90;           // 停止值：輸入 s 後伺服還在慢慢轉，就把這個數字改成 88～92 試到不動
int SPEED = 40;                         // 轉速：停止值往上或往下差多少，越大越快（最多 90）
int L_DIR = 1, R_DIR = -1;              // 收緊的方向：輸入 l 卻變鬆，就把那一邊的 1 和 -1 對調
unsigned long WIND_MS = 5000;           // 從全鬆到全緊要轉幾毫秒（5 秒）：拉不夠就加大，拉太緊就減少
float SHAKE_THRESHOLD = 1.2;            // 大力甩手門檻（g）
int   SHAKE_NEEDED = 15;                // 累積幾次算掙脫
unsigned long PUMP_MS = 10000;          // 每次充氣時間（毫秒）：先用 10 秒試，用 P 指令調整
const unsigned long PUMP_MS_MAX = 35000;  // 單次充氣上限 35 秒
const unsigned long AIR_TOTAL_MAX = 35000; // 每位玩家累積充氣上限 35 秒，超過就不再打氣（換人時輸入 z 歸零）
unsigned long BIND_MAX = 10000;         // 伺服拉住的時間：10 秒，時間到自動放鬆；用 T 指令調整（秒）
const unsigned long BIND_MIN = 5000;    // 束縛至少收緊 5 秒：這之前甩夠了也要等到 5 秒才放開
const unsigned long SHAKE_GAP_MS = 70;  // 甩手兩次計數至少隔這麼久（以前每次計數會讓繩子放鬆一小段，順便佔掉這段時間）

// ---------- 狀態 ----------
Servo servoL, servoR;
bool binding = false;
unsigned long bindStart = 0, lastReport = 0;
unsigned long airTotal = 0;             // 這位玩家累積充氣了多久（換關充氣不算在這裡）
unsigned long transitTotal = 0;         // 這位玩家換關充氣（n）累積了多久
byte pumpKind = 0;                      // 這次打氣是：0 一般（束縛、p、校準）1 換關（n）2 第三關持續充氣（a）
int shakeCount = 0;
unsigned long lastShake = 0;
float lastSL = 0, lastSR = 0;            // 最近一次讀到的甩手量，回報用

void airUpdate();
void windUpdate();
void holdUpdate();
void report();
void waitMs(unsigned long ms) {          // 等待時也要餵看門狗、看氣壓、照樣回報（收線 5 秒期間 Unity 才不會以為斷線）
  unsigned long t = millis();
  while (millis() - t < ms) { wdt_reset(); airUpdate(); windUpdate(); report(); }
}

// ================= 拉力（伺服） =================
float level = 0;                         // 目前估計拉到幾成：0 放鬆、1 收緊（開機時先假設是全鬆）
void stopServos() { servoL.write(L_STOP); servoR.write(R_STOP); }
void spin(int dir) {                     // 1 = 往收線方向一直轉，-1 = 往放線方向一直轉，直到 stopServos()
  servoL.write(L_STOP + SPEED * dir * L_DIR);
  servoR.write(R_STOP + SPEED * dir * R_DIR);
}

// 束縛時的收線在背景做：一邊收一邊照樣讀陀螺儀、收指令，收到全緊就停住拉著
bool bindWinding = false;
unsigned long windStart = 0;
float windFrom = 0;
void windUpdate() {
  if (!bindWinding) return;
  float k = windFrom + (float)(millis() - windStart) / WIND_MS;
  if (k >= 1) { stopServos(); bindWinding = false; level = 1; }
  else level = k;
}
void windStop() {                        // 停掉背景收線，level 記成目前收到的位置
  if (!bindWinding) return;
  windUpdate();
  if (bindWinding) { stopServos(); bindWinding = false; }
}

void pull(float k) {                     // 轉到 k 那個鬆緊程度
  windStop();
  if (k < 0) k = 0;
  if (k > 1) k = 1;
  float d = k - level;
  if (fabs(d) < 0.02) return;
  int dir = d > 0 ? 1 : -1;              // 1 = 收緊，-1 = 放鬆
  servoL.write(L_STOP + SPEED * dir * L_DIR);
  servoR.write(R_STOP + SPEED * dir * R_DIR);
  waitMs((unsigned long)(fabs(d) * WIND_MS));
  stopServos();
  level = k;
}
void jerk()    { pull(1); waitMs(150); pull(0); }
// 慢慢收緊：分 10 小段（每段轉 WIND_MS 的一成，段與段之間停 0.4 秒；WIND_MS 5 秒時共約 9 秒），
// 段與段之間照樣收指令，任何伺服指令都會取消它
int tightenStep = 0;                     // 0 = 沒有在收，1–10 = 下一段
unsigned long tightenAt = 0;
void tighten() { tightenStep = 1; tightenAt = millis(); }
void tightenUpdate() {
  if (tightenStep == 0 || (long)(millis() - tightenAt) < 0) return;
  pull(tightenStep / 10.0);
  tightenAt = millis() + 400;
  if (++tightenStep > 10) tightenStep = 0;
}

// ================= 氣囊 =================
// 氣泵改成「背景打氣」：打氣期間 Arduino 照樣讀陀螺儀、收指令，隨時可以用 o 或 e 停掉
bool pumping = false;
unsigned long pumpStart = 0, pumpLen = 0;
bool calibrating = false;                // 正在校準打氣（c）
unsigned long calLast = 0;               // 最後一次收到 c
unsigned long calTotal = 0;              // 這次校準累積打了多久，z 歸零
unsigned long playerAirMs = 0;           // K：這位玩家校準好的充氣時間，0＝沒校準
void pumpStop() {
  unsigned long ran = pumping ? millis() - pumpStart : 0;
  if (pumping) {                         // 只算實際打了多久（校準打的也算，沒放氣就不會再打）
    if (pumpKind == 1) transitTotal += ran;
    else if (pumpKind == 0) airTotal += ran;   // 第三關持續充氣不算額度
  }
  pumpKind = 0;
  digitalWrite(PUMP, LOW);
  pumping = false;
  if (calibrating) {                     // 不管是放開、逾時、o 還是 e 停的，都回報累積多久
    calibrating = false;
    calTotal += ran;
    Serial.print("EVENT:CAL="); Serial.println(calTotal);
  }
}
void ventOpen()  { digitalWrite(VENT, LOW); }
void ventClose() { digitalWrite(VENT, HIGH); }

float kpa = 0;                           // 目前氣壓（已扣掉歸零值）
float zeroKpa = 0;                       // 開機時沒有壓力的讀數
bool zeroed = false, draining = false, airFault = false;
unsigned long lastAir = 0, calmStart = 0, emptyStart = 0;
float calmRef = 999;
int badReads = 0;

void airFail(const char *why) {          // 停泵、放氣、鎖住，直到輸入 z
  pumpStop(); ventOpen();
  if (!airFault) { Serial.print("EVENT:"); Serial.println(why); }
  airFault = true;
}
void startDrain() {                      // z：放氣，等壓力降下來才歸零
  pumpStop(); ventOpen();
  calTotal = 0;                          // 氣放掉了，校準從頭算
  if (!AIR_READY) { airTotal = 0; transitTotal = 0; return; }
  draining = true; emptyStart = millis();
}
void airUpdate() {                       // 每 10 毫秒看一次氣壓；伺服在動、整套測試中也會執行
  if (pumping && millis() - pumpStart >= pumpLen) pumpStop();   // 時間上限永遠有效，沒有感測器也一樣
  if (calibrating && millis() - calLast > CAL_KEEPALIVE_MS) pumpStop();   // 校準時放開了（或 Unity 斷線）
  holdUpdate();                          // 第三關持續充氣：補打、或沒收到 a 就停
  if (!AIR_READY || millis() - lastAir < 10) return;
  lastAir = millis();

  long sum = 0;
  for (int i = 0; i < 4; i++) sum += analogRead(PRESSURE_PIN);
  float adc = sum / 4.0;
  if (adc < 10 || adc > 980) {           // 正常範圍約 41（0 kPa）到 962（50 kPa）
    if (++badReads >= 3) { emptyStart = millis(); airFail("AIRSENSOR"); }
    return;
  }
  badReads = 0;
  float raw = (adc / 1023.0 - 0.04) / 0.018;   // MPX5050GP 規格書公式

  if (!zeroed) {                         // 開機歸零：洩氣閥開著，讀數穩定 3 秒而且接近 0 才接受
    if (fabs(raw - calmRef) > 0.15) { calmRef = raw; calmStart = millis(); }
    else if (millis() - calmStart >= 3000 && fabs(raw) < 1.5) { zeroKpa = calmRef; zeroed = true; emptyStart = millis(); }
    return;
  }
  kpa = raw - zeroKpa;

  if (kpa >= PRESS_MAX) airFail("AIROVER");
  if (pumping && kpa >= PRESS_TARGET) { pumpStop(); Serial.println("EVENT:AIROK"); }
  if (pumping && kpa < PRESS_EMPTY && airTotal + (millis() - pumpStart) >= LEAK_MS) airFail("AIRLEAK");

  if (kpa >= PRESS_EMPTY) emptyStart = millis();
  if (draining && millis() - emptyStart >= 1000) {   // 連續 1 秒沒壓力才算放完
    draining = false; airFault = false; airTotal = 0; transitTotal = 0;
    Serial.println("EVENT:AIREMPTY");
  }
}

void pumpOnce() {
  if (pumping) return;                   // 已經在打了，不重複
  if (!AIR_READY && !AIR_TIMED) { Serial.println("EVENT:AIRLOCK"); return; }
  if (airFault) { Serial.println("EVENT:AIRLOCK"); return; }
  if (AIR_READY && (!zeroed || draining)) { Serial.println("EVENT:AIRWAIT"); return; }
  if (AIR_READY && kpa >= PRESS_TARGET) { Serial.println("EVENT:AIROK"); return; }
  unsigned long ms = min(PUMP_MS, PUMP_MS_MAX);
  unsigned long total = AIR_TOTAL_MAX;
  if (!AIR_READY) { ms = min(ms, TIMED_MS_MAX); total = TIMED_TOTAL_MAX; }   // 計時打氣：上限比較短
  if (playerAirMs > 0) { ms = playerAirMs; total = playerAirMs; }   // 校準過：一次打滿這位玩家說「剛好」的量，總量也不超過
  if (airTotal >= total) { Serial.println("EVENT:AIRFULL"); return; }
  if (airTotal + ms > total) ms = total - airTotal;   // 只打到剩下的額度
  ventClose();
  digitalWrite(PUMP, HIGH);
  pumping = true; pumpStart = millis(); pumpLen = ms;
}
void calibrateHold() {                  // c：校準打氣，要一直收到 c 才會繼續打
  calLast = millis();
  if (calibrating) return;               // 還在打，只是續命
  if (pumping || binding) return;        // 束縛中或別的打氣還沒停，不校準
  if (!AIR_READY && !AIR_TIMED) { Serial.println("EVENT:AIRLOCK"); return; }
  if (airFault) { Serial.println("EVENT:AIRLOCK"); return; }
  if (AIR_READY && (!zeroed || draining)) { Serial.println("EVENT:AIRWAIT"); return; }
  ventClose();
  digitalWrite(PUMP, HIGH);
  pumping = true; pumpStart = millis(); pumpLen = 0xFFFFFFFFUL;   // 沒有時間上限：放開（0.3 秒沒收到 c）、o、e 才停
  calibrating = true;
}
// ---- 束縛中的充氣：從抓住一直打到放開，只受這位玩家的總量上限（有感測器時還有目標壓力）限制 ----
bool bindEnded = false;                  // 束縛結束過（冷卻從那時算起）
bool bindAirOff = false;                 // 這次束縛中有人按了 o 或 f：不再自動打氣，下次束縛才恢復
unsigned long bindEndAt = 0;
bool airCooling() { return bindEnded && millis() - bindEndAt < AIR_COOLDOWN_MS; }
void pumpBind(bool announce) {           // 束縛中每圈呼叫；announce：束縛剛開始，打不了氣時回報一次原因
  if (pumping || bindAirOff) return;
  if (airCooling()) { if (announce) Serial.println("EVENT:AIRCOOL"); return; }
  if ((!AIR_READY && !AIR_TIMED) || airFault) { if (announce) Serial.println("EVENT:AIRLOCK"); return; }
  if (AIR_READY && (!zeroed || draining)) { if (announce) Serial.println("EVENT:AIRWAIT"); return; }
  if (AIR_READY && kpa >= PRESS_TARGET - 0.3) return;   // 有感測器：到目標壓力就停，掉下來再補
  unsigned long total = AIR_READY ? AIR_TOTAL_MAX : TIMED_TOTAL_MAX;
  if (playerAirMs > 0) total = playerAirMs;             // 校準過：這位玩家說「剛好」的量
  if (airTotal >= total) { if (announce) Serial.println("EVENT:AIRFULL"); return; }
  ventClose();
  digitalWrite(PUMP, HIGH);
  pumping = true; pumpStart = millis(); pumpLen = total - airTotal;   // 一直打，用完總量自動停；放開時 endBind 停
}

// ---- 換關充氣（n）：進正式關卡時打一次，額度另外算 ----
void pumpTransit() {
  if (pumping) return;
  if ((!AIR_READY && !AIR_TIMED) || airFault) { Serial.println("EVENT:AIRLOCK"); return; }
  if (AIR_READY && (!zeroed || draining)) { Serial.println("EVENT:AIRWAIT"); return; }
  if (AIR_READY && kpa >= PRESS_TARGET) { Serial.println("EVENT:AIROK"); return; }
  if (transitTotal >= TRANSIT_TOTAL_MAX) { Serial.println("EVENT:AIRFULL"); return; }
  unsigned long left = TRANSIT_TOTAL_MAX - transitTotal;
  ventClose();
  digitalWrite(PUMP, HIGH);
  pumping = true; pumpKind = 1; pumpStart = millis(); pumpLen = min(TRANSIT_PUMP_MS, left);
}

// ---- 第三關持續充氣（a）：Unity 在 Level003 每 0.5 秒送一次 a，AIR_HOLD_GAP_MS 沒收到就停 ----
bool holdOn = false;                     // 正在收到 a
bool holdOff = false;                    // 這一段有人按了 o、e、f、z：不再自動打，等 Unity 停送一陣子再送才恢復
unsigned long holdLast = 0;
void holdKeepalive() {
  if (!holdOn) holdOff = false;          // 新的一段（例如重新進 Level003）
  holdOn = true; holdLast = millis();
}
void holdUpdate() {
  if (!holdOn) return;
  if (millis() - holdLast > AIR_HOLD_GAP_MS) {   // Unity 停送了
    holdOn = false;
    if (pumping && pumpKind == 2) pumpStop();
    return;
  }
  if (pumping || holdOff || airFault || calibrating || airCooling()) return;   // 掙脫後 5 秒不打
  if (!AIR_READY && !AIR_TIMED) return;
  if (AIR_READY && (!zeroed || draining || kpa >= PRESS_TARGET - 0.3)) return;   // 有感測器：到目標壓力就停，掉下來再補
  ventClose();
  digitalWrite(PUMP, HIGH);
  pumping = true; pumpKind = 2; pumpStart = millis(); pumpLen = 0xFFFFFFFFUL;   // 不限時間，沒收到 a 或 o、e 才停
}

void startBind() {
  if (binding) return;
  binding = true;
  bindStart = millis();
  shakeCount = 0;
  bindAirOff = false;
  pumpBind(true);
  windStop();
  if (level < 0.98) {                    // 從目前位置往全緊慢慢收（全鬆開始要 WIND_MS），收線期間照樣偵測甩手
    windFrom = level; windStart = millis(); bindWinding = true;
    spin(1);
  }
}
void endBind(bool escaped) {             // 掙脫、逾時、x 都會停止束縛的打氣；只有掙脫後 AIR_COOLDOWN_MS 內不打任何氣
  if (binding && escaped) { bindEnded = true; bindEndAt = millis(); }
  if (pumpKind == 0 || (binding && escaped)) pumpStop();   // x、逾時不打斷換關充氣和第三關持續充氣（e、o 照樣全停）
  if (VENT_ON_RELEASE) ventOpen(); binding = false; shakeCount = 0; pull(0);
}

// ================= 感測器 =================
void wakeIMU(int addr) {
  Wire.beginTransmission(addr); Wire.write(0x6B); Wire.write(0); Wire.endTransmission();
  Wire.beginTransmission(addr); Wire.write(0x1C); Wire.write(0x10); Wire.endTransmission();   // 加速度範圍 ±8g（預設 ±2g 甩手會頂到上限）
}
float readShake(int addr) {
  Wire.beginTransmission(addr); Wire.write(0x3B); Wire.endTransmission(false);
  Wire.requestFrom((uint8_t)addr, (uint8_t)6);
  if (Wire.available() < 6) return -1;
  int16_t ax = (Wire.read() << 8) | Wire.read();
  int16_t ay = (Wire.read() << 8) | Wire.read();
  int16_t az = (Wire.read() << 8) | Wire.read();
  float x = ax / 4096.0, y = ay / 4096.0, z = az / 4096.0;   // ±8g：4096 = 1g
  return fabs(sqrt(x * x + y * y + z * z) - 1.0);   // 扣掉重力，靜止接近 0
}

// ================= 指令 =================
// ================= 整套測試（q） =================
// 氣泵連續打 35 秒；同一時間伺服「連續收線轉 5 秒 → 連續放線轉 5 秒」做兩輪。
// 測試中輸入 e 或 o 會立刻中止：氣泵停，並把已經收進來的線放回去。輸入 s 則是氣泵停、伺服停在原地不放線。
unsigned long DEMO_SPIN_MS = 5000;      // 整套測試裡每次連續轉幾毫秒（拉 5 秒、放 5 秒）
int demoDir = 0;                         // 現在往哪轉：1 收線、-1 放線、0 停
long demoNet = 0;                        // 目前淨收了幾毫秒的線
void demoUnwind() {                      // 把淨收進來的線放回去；放線途中輸入 s 會停在原地
  if (demoNet > 0) {
    spin(-1);
    unsigned long t = millis();
    while (millis() - t < (unsigned long)demoNet) {
      wdt_reset();
      if (Serial.available() && Serial.read() == 's') break;
      waitMs(5);
    }
  }
  stopServos();
  demoNet = 0;
  level = 0;
}
bool demoWait(unsigned long ms) {        // 等待時照樣停氣泵、聽緊急指令；被中止就回傳 false
  unsigned long t = millis(), last = t;
  while (millis() - t < ms) {
    wdt_reset();
    unsigned long now = millis();
    demoNet += demoDir * (long)(now - last);
    last = now;
    if (pumping && millis() - pumpStart >= pumpLen) pumpStop();
    if (Serial.available()) {
      char c = Serial.read();
      if (c == 'e' || c == 'o' || c == 's') {
        stopServos(); pumpStop();
        if (c == 'e') ventOpen();
        demoDir = 0;
        if (c == 's') { demoNet = 0; level = 0; }   // s：停在原地，當成全鬆
        else demoUnwind();
        Serial.println("DEMO:STOPPED");
        return false;
      }
    }
    waitMs(10);
  }
  demoNet += demoDir * (long)(millis() - last);
  return true;
}
void demo() {
  endBind(false);                        // 先回到全鬆再開始，淨收線量才算得準
  demoNet = 0;
  if (airTotal > 0) Serial.println("DEMO:WARNING 這位玩家已經打過氣，35 秒會被扣掉已打的時間，要打滿請先放氣再輸入 z");
  unsigned long keep = PUMP_MS;
  PUMP_MS = 35000;
  pumpOnce();                            // 背景打氣 35 秒
  PUMP_MS = keep;
  unsigned long t0 = millis();
  Serial.println("DEMO:START 打氣 35 秒");
  for (int i = 1; i <= 2; i++) {
    Serial.print("DEMO:PULL "); Serial.println(i);
    demoDir = 1; spin(1);                // 往收線方向一直轉 5 秒
    if (!demoWait(DEMO_SPIN_MS)) return;
    Serial.print("DEMO:RELEASE "); Serial.println(i);
    demoDir = -1; spin(-1);              // 往放線方向一直轉 5 秒，把線放回來
    if (!demoWait(DEMO_SPIN_MS)) return;
  }
  stopServos();
  demoDir = 0; demoNet = 0;
  level = 0;
  unsigned long used = millis() - t0;
  if (pumping && used < 35000) { Serial.println("DEMO:等氣泵打完"); if (!demoWait(35000 - used)) return; }
  pumpStop();
  Serial.println("DEMO:DONE");
}

void printSettings() {                  // 把目前的數字印出來，調好後抄回程式最上面
  Serial.print("SET: L_STOP="); Serial.print(L_STOP);
  Serial.print(" R_STOP=");      Serial.print(R_STOP);
  Serial.print(" SPEED=");       Serial.print(SPEED);
  Serial.print(" L_DIR=");       Serial.print(L_DIR);
  Serial.print(" R_DIR=");       Serial.print(R_DIR);
  Serial.print(" WIND_MS=");     Serial.print(WIND_MS);
  Serial.print(" PUMP_MS=");     Serial.print(PUMP_MS);
  Serial.print(" BIND_MAX=");    Serial.print(BIND_MAX);
  Serial.print(" SHAKE_THRESHOLD="); Serial.print(SHAKE_THRESHOLD, 2);
  Serial.print(" SHAKE_NEEDED="); Serial.print(SHAKE_NEEDED);
  Serial.print(" AIR_USED=");    Serial.print(airTotal);
  Serial.print(" AIR_READY=");   Serial.print(AIR_READY || AIR_TIMED ? 1 : 0);   // 1＝會打氣（遊戲靠這個判斷）
  Serial.print(" AIR_TIMED=");   Serial.print(!AIR_READY && AIR_TIMED ? 1 : 0);
  Serial.print(" PRESS_TARGET="); Serial.print(PRESS_TARGET, 1);
  Serial.print(" PRESS_MAX=");   Serial.print(PRESS_MAX, 1);
  Serial.print(" AIR_CAL=");     Serial.print(playerAirMs);   // K 設的這位玩家充氣時間（遊戲靠這個確認有沒有設好）
  Serial.print(" CAL_USED=");    Serial.print(calTotal);
  Serial.print(" TRANSIT_USED="); Serial.print(transitTotal);
  Serial.print(" HOLD=");        Serial.print(holdOn && !holdOff ? 1 : 0);
  Serial.print(" ZEROED=");      Serial.print(zeroed ? 1 : 0);
  Serial.print(" FAULT=");       Serial.println(airFault ? 1 : 0);
}

// min、max、constrain 是巨集，會把參數重複執行；parseInt() 要先存成變數再放進去，否則第二次讀到 0
void handleSerial() {
  long n;
  while (Serial.available()) {
    int c = Serial.read();
    if (c > 0 && strchr("jlrbxesq", c)) tightenStep = 0;   // 其他伺服指令優先，取消慢慢收緊
    switch (c) {
      case 'j': jerk(); break;
      case 't': tighten(); break;
      case 'l': pull(1); break;
      case 'r': pull(0); break;
      case 'b': startBind(); break;
      case 'p': pumpOnce(); break;
      case 'x': endBind(false); break;
      case 'z': startDrain(); holdOff = true; break;
      case 'f': pumpStop(); ventOpen(); bindAirOff = binding; holdOff = true; break;    // 立刻放氣（束縛中也不再自動打）
      case 'e': pumpStop(); ventOpen(); endBind(false); holdOff = true; break;
      case 's': windStop(); stopServos(); level = 0; break;   // 立刻停轉，並把目前位置當成「全鬆」
      // ---- 調整模式：大寫字母＋數字，不用重新上傳就能改（重開機會恢復程式裡的數字）----
      case 'A': L_STOP = Serial.parseInt(); stopServos(); printSettings(); break;   // A91 左停止值
      case 'B': R_STOP = Serial.parseInt(); stopServos(); printSettings(); break;   // B89 右停止值
      case 'V': n = Serial.parseInt(); SPEED = constrain(n, 5, 90); printSettings(); break; // V40 轉速
      case 'W': WIND_MS = Serial.parseInt(); printSettings(); break;               // W900 拉多長
      case 'P': n = Serial.parseInt(); PUMP_MS = constrain(n, 0L, (long)PUMP_MS_MAX); printSettings(); break; // P10000 每次充氣（毫秒）
      case 'T': n = Serial.parseInt(); BIND_MAX = max(10L, n) * 1000UL; printSettings(); break;            // T10 伺服拉住幾秒（最少 10）
      case 'H': n = Serial.parseInt(); PRESS_TARGET = constrain(n / 10.0, PRESS_EMPTY + 0.5, PRESS_MAX - 1); printSettings(); break; // H30 = 3.0 kPa
      case 'n': pumpTransit(); break;                 // 換關充氣
      case 'a': holdKeepalive(); break;               // 第三關持續充氣（Unity 每 0.5 秒送一次）
      case 'o': pumpStop(); bindAirOff = binding; holdOff = true; break;   // 立刻停止打氣（束縛中也不再自動打）
      case 'c': calibrateHold(); break;                                                           // 校準打氣（按住期間一直送）
      case 'K': n = Serial.parseInt(); playerAirMs = max(0L, n); printSettings(); break;          // K4200 這位玩家充氣 4.2 秒
      case 'q': demo(); break;                                                                    // 整套測試：打氣 35 秒＋拉放兩輪                                                                  // 立刻停止打氣
      case 'G': SHAKE_THRESHOLD = Serial.parseInt() / 100.0; printSettings(); break; // G120 = 1.2g 甩手門檻
      case 'N': n = Serial.parseInt(); SHAKE_NEEDED = max(1L, n); printSettings(); break; // N15 甩幾次掙脫
      case '[': L_DIR = -L_DIR; printSettings(); break;   // 左手方向對調
      case ']': R_DIR = -R_DIR; printSettings(); break;   // 右手方向對調
      case '?': printSettings(); break;
    }
  }
}

void setup() {
  pinMode(PUMP, OUTPUT); digitalWrite(PUMP, LOW);   // 開機或重啟時氣泵一定先停
  pinMode(VENT, OUTPUT); ventOpen();                // 洩氣閥先打開
  servoL.attach(SERVO_L_PIN);
  servoR.attach(SERVO_R_PIN);
  stopServos();                          // 360 度伺服開機先停住
  Serial.begin(115200);
  Serial.setTimeout(50);                 // 調整指令的數字最多等 0.05 秒
  Wire.begin();
  Wire.setClock(50000);                  // 陀螺儀線約 1 公尺，放慢一點比較穩
  Wire.setWireTimeout(3000, true);       // 陀螺儀線鬆掉時不會卡死
  wakeIMU(IMU_L);
  wakeIMU(IMU_R);
  wdt_enable(WDTO_2S);                   // 程式卡住超過 2 秒自動重啟
  Serial.println("EVENT:READY");
}

void loop() {
  wdt_reset();
  handleSerial();

  if (pumping && millis() - pumpStart >= pumpLen) pumpStop();   // 時間到自動停
  tightenUpdate();
  waitMs(30);                            // 每圈固定 30 毫秒，甩手次數才算得準（原本由麥克風讀取佔掉這段時間）
  float sl = readShake(IMU_L), sr = readShake(IMU_R);
  lastSL = sl; lastSR = sr;

  // 試煉三：束縛中繩子一直收緊（windUpdate），甩手累積掙脫進度；甩夠了而且已經收緊 BIND_MIN 才放開
  if (binding) {
    pumpBind(false);                     // 束縛中一直打氣（有感測器時壓力掉了會補）
    if ((sl > SHAKE_THRESHOLD || sr > SHAKE_THRESHOLD) && shakeCount < SHAKE_NEEDED && millis() - lastShake >= SHAKE_GAP_MS) {
      shakeCount++;
      lastShake = millis();
    }
    // 先回報事件再放線：放線要好幾秒，Unity 才不會晚那麼久才讓觸手放開
    if (shakeCount >= SHAKE_NEEDED && millis() - bindStart >= BIND_MIN) { Serial.println("EVENT:ESCAPE"); endBind(true); }
    else if (millis() - bindStart > BIND_MAX) { Serial.println("EVENT:TIMEOUT"); endBind(false); }
  }

  report();
}

// 【補寫】回報格式原文貼上時被截斷，依檔頭的回報格式補回，待與 Motish 的原檔核對
void report() {                          // 每 0.1 秒一行；伺服在轉、在等待時也會從 waitMs 呼叫
  if (millis() - lastReport < 100) return;
  lastReport = millis();
  Serial.print("SL:");        Serial.print(lastSL, 2);
  Serial.print(",SR:");       Serial.print(lastSR, 2);
  Serial.print(",BIND:");     Serial.print(binding ? 1 : 0);
  Serial.print(",STRUGGLE:"); Serial.print(min(100, shakeCount * 100 / SHAKE_NEEDED));
  Serial.print(",PUMP:");     Serial.print(pumping ? 1 : 0);
  if (AIR_READY) { Serial.print(",KPA:"); Serial.print(kpa, 2); }
  Serial.println();
}
