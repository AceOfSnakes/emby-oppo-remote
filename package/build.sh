# 1. Compress your DLL into package.tgz
tar -czf package.tgz -C payload .

# 2. Ensure scripts are executable
chmod +x scripts/*

# 3. Bundle everything into the final .spk
tar -cf EmbyOppo-1.0.0.spk INFO package.tgz conf scripts PACKAGE_ICON.PNG PACKAGE_ICON_256.PNG WIZARD_UIFILES
