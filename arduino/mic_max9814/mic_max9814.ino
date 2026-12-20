// MAX9814 麥克風測試：VDD→3.3V、GND→GND、OUT→A0，序列埠 115200
const int MIC = A0;

void setup() {
  Serial.begin(115200);
}

void loop() {
  unsigned long start = millis();
  int lo = 1023, hi = 0;
  while (millis() - start < 50) {      // 取 50 毫秒的音量
    int v = analogRead(MIC);
    if (v < lo) lo = v;
    if (v > hi) hi = v;
  }
  Serial.print(hi - lo); Serial.print(" "); Serial.println((lo + hi) / 2);  // 音量、中心電壓（接好約 256）
}
